// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Hevc
{
    internal class HevcInterpolationTaps
    {
        private readonly short[] weights;

        public HevcInterpolationTaps(params ReadOnlySpan<short> weights)
        {
            if (weights.Length is not (4 or 8)) { throw new ArgumentOutOfRangeException(nameof(weights)); }
            this.weights = weights.ToArray();
            Word01 = WordPair(weights[0], weights[1]);
            Word23 = WordPair(weights[2], weights[3]);
            Byte01 = BytePair(weights[0], weights[1]);
            Byte23 = BytePair(weights[2], weights[3]);
            if (weights.Length == 8)
            {
                Word45 = WordPair(weights[4], weights[5]);
                Word67 = WordPair(weights[6], weights[7]);
                Byte45 = BytePair(weights[4], weights[5]);
                Byte67 = BytePair(weights[6], weights[7]);
            }
        }

        public ReadOnlySpan<short> Weights => weights;
        public int Length => weights.Length;
        public Vector128<short> Word01 { get; }
        public Vector128<short> Word23 { get; }
        public Vector128<short> Word45 { get; }
        public Vector128<short> Word67 { get; }
        public Vector128<sbyte> Byte01 { get; }
        public Vector128<sbyte> Byte23 { get; }
        public Vector128<sbyte> Byte45 { get; }
        public Vector128<sbyte> Byte67 { get; }

        private static Vector128<short> WordPair(short first, short second) =>
            Vector128.Create(first, second, first, second, first, second, first, second);

        private static Vector128<sbyte> BytePair(short first, short second) =>
            Vector128.ZipLower(Vector128.Create((sbyte)first), Vector128.Create((sbyte)second));
    }
}
