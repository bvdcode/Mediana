// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal static class H264InterEncoder
    {
        public static MediaBuffer? Encode(VideoFrame input, H264Picture target, H264Picture reference, int frameNumber, int quantizer,
            MediaBufferAllocator allocator, H264EncoderOptions options, int maximumBytes, bool measureOverflow, out int encodedLength,
            CancellationToken token, H264MotionReference? interpolation = null, H264EncodingSliceRows? rows = null)
        {
            using H264BitWriter bits = new(allocator, maximumBytes, 0x41, lengthPrefixed: true, measureOverflow: true);
            int first = rows?.Start ?? 0;
            int end = rows?.End ?? target.Height;
            bits.WriteUnsigned((uint)(first / 16 * target.Sequence.WidthInMbs));
            bits.WriteUnsigned(5);
            bits.WriteUnsigned(0);
            bits.WriteBits((uint)frameNumber, 4);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteSigned(quantizer - options.Quantizer);
            H264EncoderDeblocking.WriteHeader(bits, options.Deblocking);
            H264SourcePicture sourcePicture = new(input);
            H264CavlcEncodingSyntax syntax = new(bits, target);
            Span<byte> samples = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> prediction = stackalloc byte[384];
            Span<byte> intraPrediction = stackalloc byte[384];
            Span<int> coefficients = stackalloc int[256 + H264ChromaEncoder.CoefficientCount];
            int skipped = 0;
            int previousQuantizer = quantizer;
            for (int y = first; y < end; y += 16)
            {
                for (int x = 0; x < target.Width; x += 16)
                {
                    token.ThrowIfCancellationRequested();
                    H264SourceMacroblock source = new(sourcePicture, x, y, samples);
                    H264FastIntraProbe probe = new(intraPrediction);
                    (int predictedX, int predictedY) = H264MotionPrediction.Predict(target, H264ReferenceList.L0, x, y, 16, 16, 0, 0);
                    (int motionX, int motionY, int difference) = H264MotionSearch.SelectWithDifference<H264FastMacroblockAnalysis>(source, reference, target, x, y,
                        options.MotionSearchRange, prediction, token, interpolation, quantizer, out _, lumaFirst: false, ref probe,
                        preparedPredictor: (predictedX, predictedY), integerMotionLimits: H264IntegerMotionLimits.Cavlc);
                    H264FastIntraScore? spatial = probe.Selected ? probe.Score : null;
                    if (spatial is H264FastIntraScore intra)
                    {
                        target.PredictMacroblock(0, x, y, intra.Mode, intraPrediction[..256]);
                        target.PredictChromaMacroblock(x / 2, y / 2, intra.ChromaMode, intraPrediction[256..]);
                    }
                    (int skipX, int skipY) = spatial is null ? H264MotionPrediction.Skip(target, x, y) : (0, 0);
                    int macroblockQuantizer = quantizer;
                    while (true)
                    {
                        int pattern = 0;
                        if (spatial is not null)
                        {
                            pattern = H264Intra16Encoder.AnalyzePrediction(source, macroblockQuantizer, intraPrediction, coefficients);
                        }
                        else if (difference != 0)
                        {
                            pattern = AnalyzeLuma(source.Luma, macroblockQuantizer, prediction[..256], coefficients[..256]);
                            pattern |= H264ChromaEncoder.Analyze(source.Chroma, macroblockQuantizer, prediction[256..], coefficients[256..]) << 4;
                        }
                        bool skip = spatial is null && pattern == 0 && motionX == skipX && motionY == skipY;
                        H264BitWriterCheckpoint start = bits.CreateCheckpoint();
                        H264BitWriterCheckpoint macroblock = default;
                        int effectiveQuantizer = previousQuantizer;
                        if (!skip)
                        {
                            bits.WriteUnsigned((uint)skipped);
                            macroblock = bits.CreateCheckpoint();
                            if (spatial is H264FastIntraScore choice)
                            {
                                H264Intra16Encoder.WriteCavlcHeader(bits, H264SliceKind.P, choice.Mode, choice.ChromaMode,
                                    pattern, macroblockQuantizer, previousQuantizer);
                                effectiveQuantizer = macroblockQuantizer;
                            }
                            else
                            {
                                bits.WriteUnsigned(0);
                                bits.WriteSigned(motionX - predictedX);
                                bits.WriteSigned(motionY - predictedY);
                                bits.WriteUnsigned((uint)H264InterMacroblock.CodedPatterns.IndexOf((byte)pattern));
                                if (pattern != 0)
                                {
                                    H264MacroblockEncoding.WriteQuantizerDelta(bits, previousQuantizer, macroblockQuantizer);
                                    effectiveQuantizer = macroblockQuantizer;
                                }
                            }
                        }
                        bool written;
                        if (spatial is not null)
                        {
                            target.SetMotion(H264ReferenceList.L0, x, y, 16, 16, -1, 0, 0);
                            written = H264Intra16Encoder.TryWrite(syntax, target, x, y, macroblockQuantizer, pattern, intraPrediction, coefficients);
                        }
                        else
                        {
                            target.SetMotion(H264ReferenceList.L0, x, y, 16, 16, 0, motionX, motionY);
                            target.Quantizers[y / 16 * target.Sequence.WidthInMbs + x / 16] = (byte)effectiveQuantizer;
                            written = TryWriteLuma(syntax, target, x, y, macroblockQuantizer, pattern, prediction[..256], coefficients[..256]) &&
                                H264ChromaEncoder.TryWrite(syntax, target, x / 2, y / 2, macroblockQuantizer, pattern >> 4, prediction[256..], coefficients[256..]);
                        }
                        if (written && (skip || H264MacroblockEncoding.Fits(bits, macroblock)))
                        {
                            skipped = skip ? skipped + 1 : 0;
                            previousQuantizer = effectiveQuantizer;
                            break;
                        }
                        if (written && H264PcmMacroblockEncoder.TryWrite(bits, macroblock, source, target, x, y, H264SliceKind.P))
                        {
                            skipped = 0;
                            break;
                        }
                        bits.Restore(start);
                        macroblockQuantizer = H264MacroblockEncoding.IncreaseQuantizer(macroblockQuantizer);
                        token.ThrowIfCancellationRequested();
                    }
                    if (!measureOverflow && bits.EncodedLength > maximumBytes)
                    {
                        encodedLength = bits.EncodedLength;
                        return null;
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            if (skipped != 0)
            {
                bits.WriteUnsigned((uint)skipped);
            }
            MediaBuffer? result = bits.TryFinish();
            encodedLength = bits.EncodedLength;
            return result;
        }

        internal static int AnalyzeLuma(ReadOnlySpan<byte> source, int qp, ReadOnlySpan<byte> prediction, Span<int> coefficients)
        {
            if (!source.ContainsAnyExcept(source[0]) && !prediction.ContainsAnyExcept(prediction[0]))
            {
                int dc = H264ForwardTransform.QuantizeConstantBlock(source[0] - prediction[0], qp, false);
                coefficients.Clear();
                if (dc == 0) { return 0; }
                for (int index = 0; index < 256; index += 16)
                {
                    coefficients[index] = dc;
                }
                return 15;
            }
            if (H264ForwardTransform.CanQuantizeLumaGroup(qp))
            {
                return AnalyzeLumaGroups(source, qp, prediction, coefficients);
            }
            int pattern = 0;
            for (int index = 0; index < 16; index += 2)
            {
                (int blockX, int blockY) = H264Picture.LumaBlockPosition(index);
                int offset = blockY * 16 + blockX;
                Span<int> levels = coefficients.Slice(index * 16, 32);
                H264ForwardTransform.QuantizePair(source[offset..], 16, prediction[offset..], 16, qp,
                    levels[..16], levels[16..]);
                if (levels.ContainsAnyExcept(0))
                {
                    pattern |= 1 << (index / 4);
                }
            }
            return pattern;
        }

        private static int AnalyzeLumaGroups(ReadOnlySpan<byte> source, int qp, ReadOnlySpan<byte> prediction, Span<int> coefficients)
        {
            int pattern = 0;
            for (int group = 0; group < 4; group++)
            {
                int block = group * 4;
                (int blockX, int blockY) = H264Picture.LumaBlockPosition(block);
                int offset = blockY * 16 + blockX;
                if (H264ForwardTransform.QuantizeLumaGroup(source[offset..], 16, prediction[offset..], 16,
                    qp, coefficients.Slice(block * 16, 64)))
                {
                    pattern |= 1 << group;
                }
            }
            return pattern;
        }

        internal static bool TryWriteLuma<TSyntax>(TSyntax syntax, H264Picture target, int x, int y, int qp, int pattern,
            ReadOnlySpan<byte> prediction, ReadOnlySpan<int> coefficients, bool reconstruct = true) where TSyntax : IH264EncodingSyntax
        {
            if ((pattern & 15) == 0)
            {
                if (reconstruct)
                {
                    target.WriteZeroResidualBlock(0, x, y, 16, prediction, 16);
                }
                return true;
            }
            for (int index = 0; index < 16; index++)
            {
                (int blockX, int blockY) = H264Picture.LumaBlockPosition(index);
                ReadOnlySpan<int> levels = coefficients.Slice(index * 16, 16);
                int count = 0;
                if ((pattern & (1 << (index / 4))) != 0 &&
                    !syntax.TryWriteResidual(H264ResidualCategory.Luma4x4, 0, x + blockX, y + blockY, levels, out count))
                {
                    return false;
                }
                if (count == 0)
                {
                    if (reconstruct)
                    {
                        target.WriteZeroResidualBlock(0, x + blockX, y + blockY, 4, prediction[(blockY * 16 + blockX)..], 16);
                    }
                    continue;
                }
                target.Counts(0)[target.BlockIndex(0, x + blockX, y + blockY)] = (byte)count;
                if (reconstruct)
                {
                    target.Reconstruct4x4(0, x + blockX, y + blockY, prediction[(blockY * 16 + blockX)..], 16, levels, qp);
                }
            }
            return true;
        }
    }
}
