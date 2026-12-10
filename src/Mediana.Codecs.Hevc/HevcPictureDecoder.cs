// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.Hevc
{
    internal class HevcPictureDecoder : IDisposable
    {
        private readonly MediaBufferAllocator allocator;
        private readonly ReconstructionWorkspace workspace;
        private readonly HevcMotionCompensator compensator;
        private HevcMotionField? workingMotion;
        private bool disposed;

        public HevcPictureDecoder(MediaBufferAllocator allocator)
        {
            this.allocator = allocator ?? throw new ArgumentNullException(nameof(allocator));
            workspace = new();
            bool initialized = false;
            try { compensator = new(allocator); initialized = true; }
            finally { if (!initialized) { workspace.Dispose(); } }
        }

        public HevcReferencePicture Decode(IReadOnlyList<HevcSliceHeader> slices, HevcReferenceSet references, int order, CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            PicturePartitions partitions = HevcSliceHeaders.Partition(slices);
            HevcSliceHeader first = slices[0];
            SequenceParameters sequence = first.Picture.Sequence;
            DecodedPicture picture = new(sequence, allocator);
            bool completed = false;
            try
            {
                HevcMotionField motion = GetMotion(sequence);
                using CodingBlockMap blocks = new(sequence.Width, sequence.Height, partitions);
                SaoFilter sao = new(first, partitions);
                HevcSliceDecoder? decoder = null;
                foreach (HevcSliceHeader segment in slices)
                {
                    if (!segment.IsDependent)
                    {
                        decoder = StartSlice(segment, references.CreateLists(segment), picture, blocks, motion, sao, order);
                    }
                    (decoder ?? throw new InvalidDataException("Missing independent HEVC slice.")).DecodeSegment(segment, cancellationToken);
                }
                DeblockingFilter.Apply(picture, first, blocks, motion);
                sao.Apply(picture, blocks);
                cancellationToken.ThrowIfCancellationRequested();
                using MediaBuffer published = picture.PublishPixels();
                HevcReferencePicture result = new(picture, order, motion.Compact(allocator));
                completed = true; return result;
            }
            finally { if (!completed) { picture.Dispose(); } }
        }

        private HevcSliceDecoder StartSlice(HevcSliceHeader slice, HevcReferenceLists references, DecodedPicture picture,
            CodingBlockMap blocks, HevcMotionField motion, SaoFilter sao, int order)
        {
            HevcCabacReader reader = new(slice.Reader, slice.Qp, slice.CabacInitializationType);
            HevcInterPredictionDecoder prediction = new(slice, reader, picture, blocks, motion, references, order, compensator);
            return new HevcSliceDecoder(slice, reader, picture, blocks, sao, workspace, prediction);
        }

        private HevcMotionField GetMotion(SequenceParameters sequence)
        {
            if (workingMotion is not null && workingMotion.Width == sequence.Width && workingMotion.Height == sequence.Height)
            { workingMotion.Reset(); return workingMotion; }
            workingMotion?.Dispose(); workingMotion = null;
            workingMotion = new(sequence.Width, sequence.Height, allocator);
            return workingMotion;
        }

        public void Dispose()
        {
            if (disposed) { return; }
            workingMotion?.Dispose(); compensator.Dispose(); workspace.Dispose(); disposed = true;
        }
    }
}
