// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal static partial class H264BidirectionalEncoder
    {
        private const int MaximumTransformSamples = 48;

        private static bool ChoosePictureTransform(H264SourcePicture input, H264Picture past, H264Picture future,
            int quantizer, int order, int motionBitWeight, CancellationToken token)
        {
            Span<byte> samples = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> predictedPast = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> predictedFuture = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> predictedBoth = stackalloc byte[H264SourceMacroblock.ByteCount];
            Span<byte> reconstructed = stackalloc byte[256];
            Span<int> coefficients = stackalloc int[256];
            Span<int> residual = stackalloc int[64];
            int columns = future.Width / 16;
            int macroblocks = columns * (future.Height / 16);
            int count = Math.Min(MaximumTransformSamples, macroblocks);
            int shift = (order & 255) % macroblocks;
            int error4 = 0;
            int error8 = 0;
            int rate4 = 0;
            int rate8 = 0;
            for (int sample = 0; sample < count; sample++)
            {
                token.ThrowIfCancellationRequested();
                int address = (sample * macroblocks / count + shift) % macroblocks;
                int x = address % columns * 16;
                int y = address / columns * 16;
                H264SourceMacroblock source = new(input, x, y, samples);
                H264BidirectionalModeDecision decision = FindPrediction(source.Samples, past, future, x, y,
                    predictedPast, predictedFuture, predictedBoth, motionBitWeight);
                ReadOnlySpan<byte> prediction = decision.SelectPrediction(predictedPast, predictedFuture, predictedBoth)[..256];
                if (source.Luma.SequenceEqual(prediction))
                {
                    continue;
                }

                int pattern4 = H264InterEncoder.AnalyzeLuma(source.Luma, quantizer, prediction, coefficients);
                rate4 += ScoreTransform4(pattern4, quantizer, prediction, coefficients, reconstructed, residual);
                error4 += SquaredError(source.Luma, reconstructed);

                int pattern8 = H264ForwardTransform8x8.Analyze(source.Luma, prediction, quantizer, coefficients);
                rate8 += ScoreTransform8(pattern8, quantizer, prediction, coefficients, reconstructed, residual);
                error8 += SquaredError(source.Luma, reconstructed);
            }

            return error8 <= error4 && rate8 < rate4;
        }

        private static int ScoreTransform4(int pattern, int qp, ReadOnlySpan<byte> prediction, ReadOnlySpan<int> coefficients,
            Span<byte> reconstructed, Span<int> residual)
        {
            prediction.CopyTo(reconstructed);
            int rate = 0;
            for (int block = 0; block < 16; block++)
            {
                if ((pattern & (1 << (block / 4))) == 0)
                {
                    continue;
                }
                rate += 4;
                ReadOnlySpan<int> levels = coefficients.Slice(block * 16, 16);
                int blockRate = EstimateRate(levels);
                if (blockRate == 0)
                {
                    continue;
                }
                rate += blockRate;
                (int x, int y) = H264Picture.LumaBlockPosition(block);
                int offset = y * 16 + x;
                if (!H264InverseTransform.TryReconstructFrame4x4(levels, qp, null, prediction[offset..], 16, reconstructed[offset..], 16))
                {
                    H264InverseTransform.Residual4x4(levels, qp, residual[..16]);
                    ReconstructBlock(prediction[offset..], reconstructed[offset..], residual, 4);
                }
            }
            return rate;
        }

        private static int ScoreTransform8(int pattern, int qp, ReadOnlySpan<byte> prediction, ReadOnlySpan<int> coefficients,
            Span<byte> reconstructed, Span<int> residual)
        {
            prediction.CopyTo(reconstructed);
            int rate = 0;
            for (int block = 0; block < 4; block++)
            {
                if ((pattern & (1 << block)) == 0)
                {
                    continue;
                }
                ReadOnlySpan<int> levels = coefficients.Slice(block * 64, 64);
                rate += EstimateRate(levels);
                int offset = (block >> 1) * 128 + (block & 1) * 8;
                if (!H264VectorInverse8x8.TryWrite(levels, qp, prediction[offset..], 16, reconstructed[offset..], 16))
                {
                    H264InverseTransform8x8.Residual(levels, qp, residual);
                    ReconstructBlock(prediction[offset..], reconstructed[offset..], residual, 8);
                }
            }
            return rate;
        }

        private static void ReconstructBlock(ReadOnlySpan<byte> prediction, Span<byte> output, ReadOnlySpan<int> residual,
            int size)
        {
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int address = y * 16 + x;
                    output[address] = (byte)Math.Clamp(prediction[address] + residual[y * size + x], 0, 255);
                }
            }
        }

        private static int EstimateRate(ReadOnlySpan<int> levels)
        {
            int last = -1;
            int rate = 0;
            for (int index = 0; index < levels.Length; index++)
            {
                int magnitude = Math.Abs(levels[index]);
                if (magnitude != 0)
                {
                    last = index;
                    rate += 8 + 4 * BitOperations.Log2((uint)magnitude);
                }
            }
            return rate + last + 1;
        }

        private static int SquaredError(ReadOnlySpan<byte> source, ReadOnlySpan<byte> output)
        {
            int error = 0;
            for (nuint i = 0; i < 256; i += 16)
            {
                error += H264SampleDifference.SumSquared16(Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(source), i),
                    Vector128.LoadUnsafe(ref MemoryMarshal.GetReference(output), i));
            }
            return error;
        }
    }
}
