// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal static class H264BidirectionalEncoder
    {
        public static MediaBuffer Encode(VideoFrame input, H264Picture target, H264Picture past, H264Picture future,
            int frameNumber, int order, int quantizer, MediaBufferAllocator allocator, H264EncoderOptions options,
            int maximumBytes, CancellationToken token)
        {
            using H264BitWriter bits = new(allocator, maximumBytes, 0x01, lengthPrefixed: true, measureOverflow: true);
            WriteHeader(bits, frameNumber, order, quantizer - options.Quantizer);
            while ((bits.BitPosition & 7) != 0)
            {
                bits.WriteFlag(true);
            }
            H264CabacEncoder arithmetic = new(bits);
            using H264CabacMacroblockState state = new(target, allocator);
            H264CabacEncodingSyntax syntax = new(arithmetic, state, target, H264SliceKind.B, quantizer);
            using H264CabacPredictionWindow motion = new(target.Width, target.Height, true, allocator);
            H264SourcePicture sourcePicture = new(input);
            Span<byte> samples = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> predictedPast = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> predictedFuture = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> predictedBoth = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<int> coefficients = stackalloc int[256 + H264ChromaEncoder.CoefficientCount];
            int macroblocks = target.Quantizers.Length;
            int address = 0;
            for (int y = 0; y < target.Height; y += 16)
            {
                for (int x = 0; x < target.Width; x += 16, address++)
                {
                    token.ThrowIfCancellationRequested();
                    motion.BeginMacroblock(address);
                    H264SourceMacroblock source = new(sourcePicture, x, y, samples);
                    H264MotionSample anchor = future.MotionAt(H264ReferenceList.L0, x + 8, y + 8);
                    (int pastX, int pastY, int futureX, int futureY) = ProjectMidpoint(anchor);
                    Predict(past, x, y, pastX, pastY, predictedPast);
                    Predict(future, x, y, futureX, futureY, predictedFuture);
                    H264BiPredictionWeights.Average.Apply(predictedPast, predictedFuture, predictedBoth);
                    int pastCost = H264SampleDifference.SumPackedMacroblock(source.Samples, predictedPast);
                    int futureCost = H264SampleDifference.SumPackedMacroblock(source.Samples, predictedFuture);
                    int combinedCost = H264SampleDifference.SumPackedMacroblock(source.Samples, predictedBoth);
                    bool both = combinedCost <= Math.Min(pastCost, futureCost);
                    bool usePast = both || pastCost <= futureCost;
                    ReadOnlySpan<byte> prediction = both ? predictedBoth : usePast ? predictedPast : predictedFuture;
                    int pattern = H264InterEncoder.AnalyzeLuma(source.Luma, quantizer, prediction[..256], coefficients[..256]);
                    int chroma = H264ChromaEncoder.Analyze(source.Chroma, quantizer, prediction[256..], coefficients[256..]);
                    if (both)
                    {
                        target.SetMotion(H264ReferenceList.L0, x, y, 16, 16, 0, pastX, pastY);
                        target.SetMotion(H264ReferenceList.L1, x, y, 16, 16, 0, futureX, futureY);
                        bool skip = pattern == 0 && chroma == 0;
                        syntax.WriteSkip(address, skip);
                        if (skip)
                        {
                            target.WriteInterPrediction(x, y, prediction);
                            arithmetic.WriteTermination(address == macroblocks - 1);
                            continue;
                        }
                        syntax.WriteBidirectionalDirectType(address);
                    }
                    else
                    {
                        syntax.WriteSkip(address, false);
                        H264ReferenceList list = usePast ? H264ReferenceList.L0 : H264ReferenceList.L1;
                        syntax.WriteBidirectionalSingleListType(address, list);
                        WriteMotion(syntax, motion, target, H264ReferenceList.L0, x, y, pastX, pastY, usePast);
                        WriteMotion(syntax, motion, target, H264ReferenceList.L1, x, y, futureX, futureY, !usePast);
                    }
                    syntax.WritePattern(address, pattern | (chroma << 4));
                    if (pattern != 0 || chroma != 0)
                    {
                        syntax.WriteQuantizerDelta(0);
                    }
                    H264InterEncoder.TryWriteLuma(syntax, target, x, y, quantizer, pattern, prediction[..256], coefficients[..256]);
                    H264ChromaEncoder.TryWrite(syntax, target, x / 2, y / 2, quantizer, chroma, prediction[256..], coefficients[256..]);
                    arithmetic.WriteTermination(address == macroblocks - 1);
                }
            }
            token.ThrowIfCancellationRequested();
            return bits.TryFinishCabac(arithmetic.BinCount, macroblocks, H264SourceMacroblock.ByteCount * 8)
                ?? throw new NotSupportedException("The H.264 B picture exceeds the packet size limit.");
        }

        private static (int PastX, int PastY, int FutureX, int FutureY) ProjectMidpoint(H264MotionSample anchor)
        {
            if (!anchor.Available || anchor.ReferenceIndex != 0)
            {
                return default;
            }
            int x = (anchor.X + 1) >> 1;
            int y = (anchor.Y + 1) >> 1;
            return (x, y, x - anchor.X, y - anchor.Y);
        }

        private static void WriteHeader(H264BitWriter bits, int frameNumber, int order, int quantizerDelta)
        {
            bits.WriteUnsigned(0);
            bits.WriteUnsigned(6);
            bits.WriteUnsigned(0);
            bits.WriteBits((uint)frameNumber, 4);
            H264EncoderConfiguration.WritePictureOrder(bits, order);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteUnsigned(0);
            bits.WriteSigned(quantizerDelta);
            H264EncoderDeblocking.WriteHeader(bits, null);
        }

        private static void WriteMotion(H264CabacEncodingSyntax syntax, H264CabacPredictionWindow motion,
            H264Picture target, H264ReferenceList list, int x, int y, int dx, int dy, bool used)
        {
            if (used)
            {
                (int px, int py) = H264MotionPrediction.Predict(target, list, x, y, 16, 16, 0, 0);
                H264CabacPictureEncoder.WriteMotion(syntax, motion, target, x, y, dx - px, false, list);
                H264CabacPictureEncoder.WriteMotion(syntax, motion, target, x, y, dy - py, true, list);
                target.SetMotion(list, x, y, 16, 16, 0, dx, dy);
            }
            else
            {
                target.SetMotion(list, x, y, 16, 16, -1, 0, 0);
            }
        }

        private static void Predict(H264Picture reference, int x, int y, int dx, int dy, Span<byte> prediction)
        {
            H264PredictionBlock.Read(reference, 0, x, y, 16, 16, dx, dy, prediction[..256]);
            H264PredictionBlock.Read(reference, 1, x, y, 16, 16, dx, dy, prediction.Slice(256, 64));
            H264PredictionBlock.Read(reference, 2, x, y, 16, 16, dx, dy, prediction.Slice(320, 64));
        }
    }
}
