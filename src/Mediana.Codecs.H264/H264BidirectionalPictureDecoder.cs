// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal static class H264BidirectionalPictureDecoder
    {
        public static H264Picture Decode(ref H264BitReader bits, H264SliceHeader header, H264BidirectionalReferences references,
            H264PictureOrder order, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (header.FirstMacroblock != 0)
            {
                throw new InvalidDataException("Single-slice reconstruction must start at macroblock zero.");
            }
            string? reason = H264Support.GetUnsupportedReason(header);
            if (header.Kind != H264SliceKind.B || reason is not null)
            {
                throw new NotSupportedException(reason ?? "B reconstruction requires a B slice.");
            }
            if (header.Picture.Cabac)
            {
                return H264CabacPictureDecoder.Decode(ref bits, header, references, order, allocator, cancellationToken);
            }
            H264Picture result = H264Picture.CreateForCoding(header.Sequence, allocator, header.Kind, header.Structure);
            bool complete = false;
            try
            {
                DecodeSlice(ref bits, header, references, order, result, result.Quantizers.Length, cancellationToken);
                H264Deblocking.Apply(result, header, cancellationToken, references.L0, references.L1);
                result.CaptureReferences(0, references.L0, references.L1);
                complete = true;
                return result;
            }
            finally
            {
                if (!complete)
                {
                    result.Dispose();
                }
            }
        }

        public static void DecodeSlice(ref H264BitReader bits, H264SliceHeader header,
            H264BidirectionalReferences references, H264PictureOrder order, H264Picture result, int endMacroblock,
            CancellationToken cancellationToken = default, int sliceIndex = 0)
        {
            result.SetScaling(header.Picture);
            int qp = header.Qp;
            H264AdaptiveReferences? adaptive = header.Layout.MacroblockAdaptiveFrameField ? new(references) : null;
            H264SpatialSkipRun spatialRun = new(result, header, references, order);
            H264SliceMap? map = result.SliceMap;
            H264CavlcSliceCursor cursor = new(header.Layout, header.Kind, header.FirstMacroblock, endMacroblock, map, sliceIndex);
            while (cursor.MoveNext(ref bits, result.Grid, out int address, out bool skipped))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (map is not null)
                {
                    result.BeginMappedMacroblock(address);
                }
                if (map is null && skipped && spatialRun.Enabled && cursor.RemainingSkip > 0 &&
                    spatialRun.TryWriteCavlc(ref cursor, address, qp))
                {
                    continue;
                }
                H264BidirectionalReferences selected = references;
                if (adaptive is not null)
                {
                    (int x, int y) = result.Grid.Position(address);
                    selected = adaptive.Get(H264MacroblockPredictionContext.Create(result, x, y).Structure);
                }
                ReadMacroblock(ref bits, result, header, selected, order, address, ref qp, skipped);
            }
            bits.ReadTrailingBits();
        }

        private static void ReadMacroblock(ref H264BitReader bits, H264Picture target, H264SliceHeader header,
            H264BidirectionalReferences references, H264PictureOrder order, int address, ref int qp, bool skip)
        {
            int type = skip ? 0 : bits.ReadUe(48);
            if (type >= 23)
            {
                H264IntraMacroblock.Read(ref bits, target, header, address, type - 23, ref qp);
                return;
            }
            (int x, int y) = target.Grid.Position(address);
            Span<byte> prediction = stackalloc byte[target.MacroblockBytes];
            if (skip)
            {
                target.Quantizers[address] = (byte)qp;
                H264DirectPrediction.ReconstructSkip(target, header, references, order, x, y, prediction);
                return;
            }
            bool noSmallPartitions = H264BidirectionalSyntax.Read(ref bits, new H264CavlcPredictionReader(), target, header, references, order, x, y, type, prediction);
            H264InterMacroblock.ReadResidual(ref bits, target, header, address, ref qp, prediction, noSmallPartitions);
        }
    }
}
