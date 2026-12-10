// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcSaoTests
    {
        [Fact]
        public void BandOffsetsWrapAndClipInBothSamplePrecisions()
        {
            AssertBand<byte>(8);
            AssertBand<ushort>(10);
        }

        [Fact]
        public void EdgeOffsetsRespectAllCategoriesAndProtectedCells()
        {
            AssertEdge<byte>(8);
            AssertEdge<ushort>(10);
        }

        private static void AssertBand<T>(int depth) where T : unmanaged, IBinaryInteger<T>
        {
            int limit = (1 << depth) - 1;
            int band = 1 << (depth - 5);
            int[] pixels = [limit, 0, band, band * 2, band * 3, limit - band];
            int[] expected = [limit, 0, band + 3, band * 2 - 2, band * 3, limit - band];
            T[] input = Enumerable.Range(0, 37).Select(x => T.CreateChecked(pixels[x % pixels.Length])).ToArray();
            T[] output = new T[input.Length];

            SaoKernel.Apply<T>(new(1, 31, 0, 7, -7, 3, -2), depth, output, input, [], [], 0, input.Length, 0, [], 4);

            Assert.Equal(Enumerable.Range(0, input.Length).Select(x => T.CreateChecked(expected[x % expected.Length])), output);
        }

        private static void AssertEdge<T>(int depth) where T : unmanaged, IBinaryInteger<T>
        {
            int limit = (1 << depth) - 1;
            int[] pixels = [1, 20, 40, 60, 160, limit - 1];
            int[] above = [2, 20, 41, 30, 159, limit - 1];
            int[] below = [3, 21, 39, 60, 150, limit];
            int[] expected = [8, 25, 40, 57, 154, limit];
            T[] input = Enumerable.Range(0, 57).Select(x => T.CreateChecked(pixels[x % pixels.Length])).ToArray();
            T[] first = Enumerable.Range(0, input.Length).Select(x => T.CreateChecked(above[x % above.Length])).ToArray();
            T[] second = Enumerable.Range(0, input.Length).Select(x => T.CreateChecked(below[x % below.Length])).ToArray();
            T[] output = input.ToArray();
            bool[] disabled = new bool[15];
            disabled[5] = true;
            disabled[11] = true;

            SaoKernel.Apply<T>(new(2, 0, 1, 7, 5, -3, -6), depth, output, input, first, second, 1, 56, 0, disabled, 4);

            Assert.Equal(Enumerable.Range(0, input.Length).Select(x => x == 0 || x == 56 || disabled[x / 4]
                ? input[x] : T.CreateChecked(expected[x % expected.Length])), output);
        }
    }
}
