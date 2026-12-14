// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    internal static class H264CabacPictureDecoder
    {
        public static H264Picture Decode(ref H264BitReader bits, H264SliceHeader header,
            H264BidirectionalReferences references, H264PictureOrder order, MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (header.FirstMacroblock != 0)
            {
                throw new InvalidDataException("Single-slice reconstruction must start at macroblock zero.");
            }
            string? reason = H264Support.GetUnsupportedReason(header);
            if (!header.Picture.Cabac || reason is not null)
            {
                throw new NotSupportedException(reason ?? "CABAC reconstruction requires a CABAC slice.");
            }
            H264Picture result = H264Picture.CreateForCoding(header.Sequence, allocator, header.Kind, header.Structure,
                H264CodedBlockFlags.Supports(header.Sequence));
            bool complete = false;
            try
            {
                DecodeSlice(ref bits, header, references, order, result, result.Quantizers.Length, allocator, cancellationToken);
                result.CaptureReferences(0, references.L0, references.L1);
                H264Deblocking.Apply(result, header, cancellationToken);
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

        public static bool DecodeSlice(ref H264BitReader bits, H264SliceHeader header,
            H264BidirectionalReferences references, H264PictureOrder order, H264Picture result, int endMacroblock,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default, bool allowExtraTrailingData = false,
            Memory<byte> sharedSyntax = default)
        {
            if (header.FirstMacroblock < 0 || endMacroblock <= header.FirstMacroblock || endMacroblock > header.Layout.MacroblockCount)
            {
                throw new ArgumentOutOfRangeException(nameof(endMacroblock));
            }
            if (header.Layout.MacroblockAdaptiveFrameField && ((header.FirstMacroblock | endMacroblock) & 1) != 0)
            {
                throw new InvalidDataException("An MBAFF slice must contain complete macroblock pairs.");
            }
            result.SetScaling(header);
            using H264CabacMacroblockState state = new(result, allocator, header.FirstMacroblock, sharedSyntax);
            H264CabacReader reader = new(ref bits, header);
            using H264CabacPredictionReader? predictionReader = header.Kind switch
            {
                H264SliceKind.I => null,
                H264SliceKind.P or H264SliceKind.B => new H264CabacPredictionReader(reader, result, allocator),
                _ => throw new NotSupportedException("CABAC reconstruction supports I, P and B slices.")
            };
            H264CabacPictureSyntax syntax = new(reader, result, state);
            H264CabacPairSyntax pairSyntax = new(result, header, reader, state);
            H264AdaptiveReferences? adaptive = header.Layout.MacroblockAdaptiveFrameField && header.Kind != H264SliceKind.I
                ? new(references) : null;
            int qp = header.Qp;
            H264Picture? stationaryReference = header.Kind == H264SliceKind.P
                ? H264InterPrediction.FindStationaryReference(result, header, references.L0) : null;
            H264SpatialSkipRun spatialRun = new(result, header, references, order);
            Span<byte> types = state.Types;
            Span<byte> quantizers = result.Quantizers;
            Span<byte> prediction = stackalloc byte[result.MacroblockBytes];
            bool nonSkippedFlagRead = false;
            for (int address = header.FirstMacroblock; address < endMacroblock; address++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                bool skipped = !nonSkippedFlagRead && pairSyntax.ReadSkip(ref bits, address);
                nonSkippedFlagRead = false;
                predictionReader?.BeginMacroblock(address);
                if (skipped && stationaryReference is not null)
                {
                    int columns = header.Sequence.WidthInMbs;
                    (int row, int column) = Math.DivRem(address, columns);
                    int runX = column * 16;
                    int runY = row * 16;
                    if (H264MotionPrediction.Skip(result, runX, runY) == (0, 0))
                    {
                        int rowEnd = address + Math.Min(endMacroblock - address, columns - column);
                        int next = H264CabacStationaryRun.Read(ref bits, reader, types, address, rowEnd,
                            endMacroblock, columns, header.FirstMacroblock, cancellationToken, out nonSkippedFlagRead);
                        int length = next - address;
                        types.Slice(address, length).Fill(H264CabacMacroblockState.Skipped);
                        quantizers.Slice(address, length).Fill((byte)qp);
                        result.WriteStationarySkip(stationaryReference, runX, runY, length);
                        syntax.ResetQuantizerDelta();
                        address = next - 1;
                        continue;
                    }
                }
                if (skipped && spatialRun.Enabled && spatialRun.TryReadCabac(ref bits, reader, types,
                    address, endMacroblock, qp, cancellationToken, out int nextAddress, out nonSkippedFlagRead))
                {
                    syntax.ResetQuantizerDelta();
                    address = nextAddress - 1;
                    continue;
                }
                int type = header.Kind switch
                {
                    H264SliceKind.I => syntax.ReadType(ref bits, address),
                    H264SliceKind.P => skipped ? 0 : H264CabacMacroblockSyntax.ReadPredictiveType(ref bits, reader),
                    H264SliceKind.B => skipped ? 0 : H264CabacMacroblockSyntax.ReadBidirectionalType(ref bits, reader,
                        state.BidirectionalTypeCondition(state.Left(address)) + state.BidirectionalTypeCondition(state.Top(address))),
                    _ => throw new NotSupportedException("CABAC reconstruction supports I, P and B slices.")
                };
                (int x, int y) = result.Grid.Position(address);
                H264BidirectionalReferences selected = adaptive is null ? references
                    : adaptive.Get(H264MacroblockPredictionContext.Create(result, x, y).Structure);
                bool inter = header.Kind switch
                {
                    H264SliceKind.I => false,
                    H264SliceKind.P => type < 5,
                    H264SliceKind.B => type < 23,
                    _ => throw new NotSupportedException("CABAC reconstruction supports I, P and B slices.")
                };
                if (skipped)
                {
                    state.Types[address] = H264CabacMacroblockState.Skipped;
                    switch (header.Kind)
                    {
                        case H264SliceKind.P:
                            H264InterPrediction.ReconstructSkip(result, header, selected.L0, x, y, prediction);
                            break;
                        case H264SliceKind.B:
                            H264DirectPrediction.ReconstructSkip(result, header, selected, order, x, y, prediction);
                            break;
                        default:
                            throw new InvalidDataException("Only P and B slices can contain skipped macroblocks.");
                    }
                    syntax.ResetQuantizerDelta();
                    result.Quantizers[address] = (byte)qp;
                }
                else if (inter)
                {
                    state.Types[address] = header.Kind switch
                    {
                        H264SliceKind.P => H264CabacMacroblockState.Inter,
                        H264SliceKind.B => type == 0 ? H264CabacMacroblockState.Direct : H264CabacMacroblockState.Inter,
                        _ => throw new InvalidDataException("The CABAC inter macroblock has an invalid slice kind.")
                    };
                    bool noSmallPartitions = true;
                    H264CabacPredictionReader interReader = predictionReader ?? throw new InvalidOperationException("The CABAC inter reader is missing.");
                    if (header.Kind == H264SliceKind.B)
                    {
                        noSmallPartitions = H264BidirectionalSyntax.Read(ref bits, interReader, result, header, selected, order, x, y, type, prediction);
                    }
                    else
                    {
                        noSmallPartitions = H264InterPrediction.Read(ref bits, interReader, result, header, selected.L0, x, y, type, prediction);
                    }
                    int pattern = syntax.ReadPattern(ref bits, address, 0);
                    if ((pattern & 15) != 0 && header.Picture.Transform8x8 && noSmallPartitions)
                    {
                        syntax.ReadTransform(ref bits, address);
                    }
                    qp = syntax.ReadQuantizer(ref bits, 0, pattern, qp);
                    result.Quantizers[address] = (byte)qp;
                    if (pattern == 0)
                    {
                        result.WriteInterPrediction(x, y, prediction);
                    }
                    else
                    {
                        H264CabacResidualReader residuals = new(reader, result, state, address);
                        H264Residuals.ReadInter(ref bits, residuals, result, header.Picture, x, y, pattern, qp, prediction);
                        residuals.CompleteMacroblock();
                    }
                }
                else
                {
                    int intraType = header.Kind switch
                    {
                        H264SliceKind.I => type,
                        H264SliceKind.P => type - 5,
                        H264SliceKind.B => type - 23,
                        _ => throw new NotSupportedException("CABAC reconstruction supports I, P and B slices.")
                    };
                    if (intraType == 25)
                    {
                        syntax.ReadPcm(ref bits, address);
                    }
                    else
                    {
                        syntax.ReadPrediction(ref bits, header, address, intraType);
                        int pattern = syntax.ReadPattern(ref bits, address, intraType);
                        qp = syntax.ReadQuantizer(ref bits, intraType, pattern, qp);
                        result.Quantizers[address] = (byte)qp;
                        H264CabacResidualReader residuals = new(reader, result, state, address);
                        H264IntraReconstruction.Read(ref bits, residuals, result, header, x, y, intraType, state.ChromaModes[address], pattern, qp);
                        residuals.CompleteMacroblock();
                    }
                }
                if (!header.Layout.MacroblockAdaptiveFrameField || (address & 1) != 0)
                {
                    reader.ReadSliceBoundary(ref bits, address == endMacroblock - 1);
                }
            }
            // Every macroblock and the final CABAC termination were decoded before inspecting the tail.
            return bits.ReadCabacPadding(allowExtraTrailingData);
        }
    }
}
