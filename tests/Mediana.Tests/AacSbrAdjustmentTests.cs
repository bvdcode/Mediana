// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Aac;

namespace Mediana.Tests
{
    public class AacSbrAdjustmentTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void SplittingConstantEnvelopesPreservesHistoryNoiseWrapAndPhase(bool smoothing, bool harmonics)
        {
            AacSbrHeader header = new(true, 5, 9, 0, 2, true, 2, 2, 2, true, !smoothing);
            AacSbrFrequencyTables tables = new();
            tables.Update(header, 48000);
            AacSbrPatches patches = new();
            patches.Update(tables, 48000);
            Complex[] single = Render(0b0000_1000);
            Complex[] split = Render(0b0010_1000);
            Assert.Equal(single, split);

            Complex[] Render(byte grid)
            {
                AacSbrAdjustment adjustment = new();
                AacSbrChannelData data = new();
                AacBitReader bits = new([grid]);
                data.Grid.Read(ref bits);
                double[] gains = new double[5 * 64];
                double[] noise = new double[5 * 64];
                Complex[] result = new Complex[5 * 40 * 64];
                for (int frame = 0; frame < 5; frame++)
                {
                    Span<Complex> samples = result.AsSpan(frame * 40 * 64, 40 * 64);
                    samples.Fill(new Complex(frame + 1, -2));
                    Array.Fill(data.NoiseRatio, 0.125 * (frame + 1));
                    Array.Fill(data.Energy, 32.0 / (frame + 1));
                    data.Harmonics[0] = harmonics && frame % 2 == 0;
                    adjustment.Process(samples, data, header, tables, patches, gains, noise, frame is 0 or 3);
                }
                return result;
            }
        }
    }
}
