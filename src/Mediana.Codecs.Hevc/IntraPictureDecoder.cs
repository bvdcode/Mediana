// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Decodes one independent intra random-access picture using exclusive plane rentals.
    /// </summary>
    internal class IntraPictureDecoder(HevcSliceHeader slice, PicturePartitions? partitions = null)
    {
        private readonly PicturePartitions? regions = partitions ?? (slice.Picture.Tiles.Enabled ? new PicturePartitions([slice]) : null);

        public async Task<DecodedPicture> DecodeAsync(int workerCount, CancellationToken cancellationToken)
        {
            if (slice.Type != HevcSliceType.I)
            {
                throw new UnsupportedHevcFeatureException("inter prediction in an intra-picture decoder");
            }
            if (workerCount < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(workerCount), workerCount, "A picture requires at least one decoding worker.");
            }
            SequenceParameters sequence = slice.Picture.Sequence;
            DecodedPicture picture = new DecodedPicture(sequence);
            bool completed = false;
            try
            {
                using CodingBlockMap blocks = new CodingBlockMap(sequence.Width, sequence.Height, regions);
                SaoFilter sao = new SaoFilter(slice, regions);
                await DecodeBlocksAsync(workerCount, picture, blocks, sao, cancellationToken).ConfigureAwait(false);
                if (regions is not null || !slice.DeblockingDisabled)
                {
                    DeblockingFilter.Apply(picture, slice, blocks);
                }
                sao.Apply(picture, blocks);
                cancellationToken.ThrowIfCancellationRequested();
                completed = true;
                return picture;
            }
            finally
            {
                if (!completed)
                {
                    picture.Dispose();
                }
            }
        }

        private async Task DecodeBlocksAsync(int workerCount, DecodedPicture picture, CodingBlockMap blocks, SaoFilter sao, CancellationToken cancellationToken)
        {
            SequenceParameters sequence = slice.Picture.Sequence;
            int ctbSize = 1 << sequence.Log2Ctb;
            int columns = ((sequence.Width + ctbSize) - 1) / ctbSize;
            int rows = ((sequence.Height + ctbSize) - 1) / ctbSize;
            int workers = Math.Min(workerCount, Math.Min(rows, (columns + 1) / 2));
            if (regions is null && slice.Picture.EntropyCodingSync && (workers > 1))
            {
                await new WavefrontDecoder(slice, picture, blocks, sao).DecodeAsync(workers, cancellationToken).ConfigureAwait(false);
                return;
            }

            using ReconstructionWorkspace workspace = new();
            if (regions is null)
            {
                StartSlice(slice, picture, blocks, sao, workspace).DecodeSegment(slice, cancellationToken);
                return;
            }

            HevcSliceDecoder? decoder = null;
            foreach (HevcSliceHeader segment in regions.Slices)
            {
                if (!segment.IsDependent)
                {
                    decoder = StartSlice(segment, picture, blocks, sao, workspace);
                }
                (decoder ?? throw new InvalidDataException("Missing independent HEVC slice.")).DecodeSegment(segment, cancellationToken);
            }
        }

        private static HevcSliceDecoder StartSlice(HevcSliceHeader slice, DecodedPicture picture,
            CodingBlockMap blocks, SaoFilter sao, ReconstructionWorkspace workspace)
        {
            HevcCabacReader reader = new(slice.Reader, slice.Qp);
            return new HevcSliceDecoder(slice, reader, picture, blocks, sao, workspace);
        }
    }
}
