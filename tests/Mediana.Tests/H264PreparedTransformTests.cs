// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;

namespace Mediana.Tests
{
    public class H264PreparedTransformTests
    {
        [Theory]
        [InlineData(8, 41)]
        [InlineData(9, 35)]
        [InlineData(10, 29)]
        [InlineData(11, 23)]
        [InlineData(12, 17)]
        [InlineData(13, 11)]
        [InlineData(14, 5)]
        public async Task FieldAndFrameLayoutsMatchWideReconstructionAtPrecisionLimits(int depth, int lastQp)
        {
            Assert.False(H264VectorInverse8x8.SupportsPrepared(lastQp + 1, depth));
            if (!H264VectorInverse8x8.IsSupported)
            {
                return;
            }
            Assert.True(H264VectorInverse8x8.SupportsPrepared(lastQp, depth));
            string root = Path.Combine(AppContext.BaseDirectory, "Data", "H264");
            byte[] states = await File.ReadAllBytesAsync(Path.Combine(root, "cabac-intra-contexts.bin"));
            byte[] large = await File.ReadAllBytesAsync(Path.Combine(root, "cabac-8x8-contexts.bin"));
            byte[] mapping = await File.ReadAllBytesAsync(Path.Combine(root, "cabac-8x8-mapping.bin"));
            int bound = 1 << (depth + 7);
            foreach (bool field in new[] { false, true })
            {
                if (field)
                {
                    for (int index = 0; index < 63; index++)
                    {
                        mapping[index * 2] = H264CabacResidual.Significant8x8Field[index];
                    }
                }
                foreach (int qp in new[] { 0, lastQp })
                {
                    int contextQp = new H264Quantizer(depth).ContextValue(qp);
                    H264CabacResidualWriter writer = new(contextQp, states);
                    writer.Initialize8x8(large, field);
                    List<int[]> blocks = [];
                    for (int index = 0; index < 64; index++)
                    {
                        int[] levels = new int[64];
                        levels[index] = index % 2 == 0 ? -17 : 23;
                        blocks.Add(levels);
                    }
                    int[] extreme = new int[64];
                    extreme[0] = -bound;
                    extreme[1] = bound - 1;
                    extreme[63] = -bound;
                    blocks.Add(extreme);
                    foreach (int[] levels in blocks)
                    {
                        writer.Write(5, 0, levels, mapping);
                    }
                    VerifyBlocks(writer.Finish(), depth, qp, field, blocks);
                }
            }
        }

        private static void VerifyBlocks(byte[] packet, int depth, int qp, bool field, List<int[]> blocks)
        {
            H264SequenceParameterSet sequence = new() { LumaBitDepth = depth, ChromaBitDepth = depth, FrameMbsOnly = !field };
            H264PictureParameterSet parameters = new(0, 0, true, false, 26, 0, 0, true, false, false, true, 1, 1, false, 0);
            H264SliceHeader header = new(sequence, parameters) { Qp = qp, Kind = H264SliceKind.I };
            H264BitReader bits = new(packet);
            H264CabacReader reader = new(ref bits, header);
            Span<int> coefficients = stackalloc int[64];
            Span<int> residual = stackalloc int[64];
            int maximum = (1 << depth) - 1;
            const int Stride = 13;
            int bytes = depth == 8 ? 1 : 2;
            Span<byte> prediction = stackalloc byte[Stride * 8 * bytes];
            Span<byte> output = stackalloc byte[prediction.Length];
            prediction.Fill(127);
            if (depth > 8)
            {
                MemoryMarshal.Cast<byte, ushort>(prediction).Fill((ushort)(maximum >> 1));
            }
            foreach (int[] levels in blocks)
            {
                coefficients.Fill(int.MinValue);
                H264CabacResidual.ReadPreparedLuma8x8(ref bits, reader, qp, coefficients,
                    out H264ResidualSymmetry symmetry, out int dc, field, depth);
                if (levels[0] != 0 && !levels.AsSpan(1).ContainsAnyExcept(0))
                {
                    Assert.Equal(levels[0], dc);
                    Assert.False(coefficients.ContainsAnyExcept(int.MinValue));
                    continue;
                }
                Assert.Equal(0, dc);
                H264InverseTransform8x8.Residual(levels, qp, residual, depth, field);
                output.Fill(0xCC);
                H264VectorInverse8x8.WritePrepared(coefficients, symmetry, prediction, Stride, output, Stride, maximum);
                for (int row = 0; row < 8; row++)
                {
                    for (int column = 0; column < 8; column++)
                    {
                        int index = row * Stride + column;
                        int actual = depth == 8 ? output[index] : MemoryMarshal.Cast<byte, ushort>(output)[index];
                        Assert.Equal(Math.Clamp((maximum >> 1) + residual[row * 8 + column], 0, maximum), actual);
                    }
                    Assert.False(output.Slice((row * Stride + 8) * bytes, (Stride - 8) * bytes).ContainsAnyExcept((byte)0xCC));
                }
            }
            Assert.True(reader.Termination(ref bits));
        }
    }
}
