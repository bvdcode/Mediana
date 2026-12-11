// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Vp8;

namespace Mediana.Tests
{
    public class Vp8LoopFilterTests
    {
        [Theory]
        [InlineData(8, true)]
        [InlineData(8, false)]
        [InlineData(16, true)]
        [InlineData(16, false)]
        [InlineData(13, true)]
        [InlineData(13, false)]
        public void VectorAndScalarEdgesAgreeOnSamplesAndPreserveSurroundingPixels(int count, bool horizontal)
        {
            const int pitch = 32;
            Random random = new(6386);
            byte[] source = new byte[pitch * pitch];
            byte[] scalar = new byte[source.Length];
            byte[] vector = new byte[source.Length];
            int step = horizontal ? pitch : 1;
            int along = horizontal ? 1 : pitch;
            bool filtered = false;
            for (int trial = 0; trial < 256; trial++)
            {
                bool simple = (trial & 1) != 0;
                bool macroblock = (trial & 2) != 0;
                bool lowerEdge = (trial & 4) != 0;
                int cross = lowerEdge ? pitch - 4 : 4;
                int startAlong = lowerEdge ? pitch - count : 0;
                int start = cross * step + startAlong * along;
                int level = 1 + trial % 63;
                int sharpness = (trial / 8) % 8;
                int inner = sharpness == 0 ? level : Math.Max(1, Math.Min(level >> (sharpness > 4 ? 2 : 1), 9 - sharpness));
                int limit = 2 * (level + (macroblock ? 2 : 0)) + inner;
                int hev = (trial / 8) % 4;
                FillEdge(source, start, step, along, count, random, trial);
                source.CopyTo(scalar, 0);
                source.CopyTo(vector, 0);

                Vp8LoopFilter.ApplyScalar(scalar, start, step, along, count, limit, inner, hev, macroblock, simple);
                Vp8LoopFilter.Apply(vector, start, step, along, count, limit, inner, hev, macroblock, simple);
                if (!scalar.AsSpan().SequenceEqual(vector))
                {
                    Assert.Fail($"VP8 loop filter mismatch on trial {trial} with level {level}, inner limit {inner} and HEV {hev}.");
                }
                filtered |= !source.AsSpan().SequenceEqual(scalar);
            }
            Assert.True(filtered);
        }

        private static void FillEdge(byte[] pixels, int start, int step, int along, int count, Random random, int trial)
        {
            random.NextBytes(pixels);
            for (int lane = 0; lane < count; lane++)
            {
                int pattern = lane % 4;
                int left = pattern == 0 ? (trial % 2 == 0 ? 2 : 253) : random.Next(256);
                int right = pattern == 0 ? (trial % 2 == 0 ? 72 : 183) : Math.Clamp(left + random.Next(-65, 66), 0, 255);
                int spread = pattern switch { 0 => 0, 1 => 4, 2 => 32, _ => 128 };
                for (int tap = -4; tap < 4; tap++)
                {
                    int center = tap < 0 ? left : right;
                    int sample = center + random.Next(-spread, spread + 1);
                    pixels[start + lane * along + tap * step] = (byte)Math.Clamp(sample, 0, 255);
                }
            }
        }
    }
}
