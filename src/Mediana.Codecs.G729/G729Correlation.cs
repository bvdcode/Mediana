// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.G729
{
    internal static class G729Correlation
    {
        public static int Dot(ReadOnlySpan<short> left, ReadOnlySpan<short> right)
        {
            int length = left.Length;
            int i = 0;
            int sum = 0;
            if (Sse2.IsSupported && length >= Vector128<short>.Count)
            {
                Vector128<int> vectorSum = Vector128<int>.Zero;
                ref short a = ref MemoryMarshal.GetReference(left);
                ref short b = ref MemoryMarshal.GetReference(right);
                for (; i <= length - Vector128<short>.Count; i += Vector128<short>.Count)
                {
                    Vector128<short> x = Vector128.LoadUnsafe(ref a, (nuint)i);
                    Vector128<short> y = Vector128.LoadUnsafe(ref b, (nuint)i);
                    vectorSum += Sse2.MultiplyAddAdjacent(x, y);
                }
                sum = Vector128.Sum(vectorSum);
            }
            for (; i < length; i++)
            {
                sum += left[i] * right[i];
            }
            return sum;
        }

        public static int DotSaturating(ReadOnlySpan<short> left, ReadOnlySpan<short> right, int initial = 0)
        {
            int sum = initial;
            for (int i = 0; i < left.Length; i++)
            {
                sum = G729FixedPoint.AddProduct(sum, left[i], right[i]);
            }
            return sum;
        }

        public static int Energy(ReadOnlySpan<short> signal, int initial = 0)
        {
            long sum = 0;
            foreach (short sample in signal)
            {
                sum += sample * sample;
            }
            return G729FixedPoint.Clip32(sum * 2 + initial);
        }
    }
}
