// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Hevc
{
    internal class DecodedPicture : IDisposable
    {
        private WritableMediaBuffer? writablePixels;
        private MediaBuffer? publishedPixels;
        private bool disposed;

        public DecodedPicture(SequenceParameters sequence)
        {
            Sequence = sequence;
            Luma = new SamplePlane(sequence.Width, sequence.Height, sequence.LumaBitDepth);
            bool initialized = false;
            try
            {
                if (sequence.ChromaFormat != 0)
                {
                    Cb = new SamplePlane(sequence.Width / sequence.SubWidthC, sequence.Height / sequence.SubHeightC, sequence.ChromaBitDepth);
                    Cr = new SamplePlane(sequence.Width / sequence.SubWidthC, sequence.Height / sequence.SubHeightC, sequence.ChromaBitDepth);
                }

                initialized = true;
            }
            finally
            {
                if (!initialized)
                {
                    Dispose();
                }
            }
        }

        /// <summary>Allocates one budgeted pixel buffer shared by reconstruction, references and published frames.</summary>
        public DecodedPicture(SequenceParameters sequence, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(sequence); ArgumentNullException.ThrowIfNull(allocator);
            Sequence = sequence;
            int lumaBytes = checked(sequence.Width * sequence.Height * ((sequence.LumaBitDepth + 7) / 8));
            int chromaWidth = sequence.Width / sequence.SubWidthC;
            int chromaHeight = sequence.Height / sequence.SubHeightC;
            int chromaBytes = sequence.ChromaFormat == 0 ? 0 : checked(chromaWidth * chromaHeight * ((sequence.ChromaBitDepth + 7) / 8));
            bool initialized = false;
            try
            {
                writablePixels = allocator.Allocate(checked(lumaBytes + 2 * chromaBytes));
                Luma = new(sequence.Width, sequence.Height, sequence.LumaBitDepth, writablePixels.Memory[..lumaBytes]);
                if (sequence.ChromaFormat != 0)
                {
                    Cb = new(chromaWidth, chromaHeight, sequence.ChromaBitDepth, writablePixels.Memory.Slice(lumaBytes, chromaBytes));
                    Cr = new(chromaWidth, chromaHeight, sequence.ChromaBitDepth, writablePixels.Memory.Slice(lumaBytes + chromaBytes, chromaBytes));
                }
                initialized = true;
            }
            finally { if (!initialized) { Dispose(); } }
        }

        public MediaBuffer PublishPixels()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (publishedPixels is null)
            {
                if (writablePixels is null) { throw new InvalidOperationException("HEVC pixel publication requires picture-owned buffer storage."); }
                Luma.Freeze(); Cb?.Freeze(); Cr?.Freeze();
                publishedPixels = writablePixels.Publish();
                writablePixels = null;
            }
            return publishedPixels.Retain();
        }

        public SequenceParameters Sequence { get; }
        public SamplePlane Luma { get; } = null!;
        public SamplePlane? Cb { get; }
        public SamplePlane? Cr { get; }

        public void Dispose()
        {
            if (disposed) { return; }
            Luma?.Dispose();
            Cb?.Dispose();
            Cr?.Dispose();
            writablePixels?.Dispose(); writablePixels = null;
            publishedPixels?.Dispose(); publishedPixels = null;
            disposed = true;
        }
    }
}
