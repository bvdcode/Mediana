// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Av1
{
    internal static partial class Av1InverseTransform
    {
        private static void TransformDctColumns(Span<int> values, int width, int height, int maximum)
        {
            Span<Vector128<int>> rows = MemoryMarshal.Cast<int, Vector128<int>>(values);
            Span<Vector128<int>> column = stackalloc Vector128<int>[height];
            int rowVectors = width / Vector128<int>.Count;
            VectorDctKernel kernel = new(maximum);
            for (int x = 0; x < rowVectors; x++)
            {
                for (int y = 0; y < height; y++) { column[y] = rows[y * rowVectors + x]; }
                Dct(column, kernel);
                for (int y = 0; y < height; y++) { rows[y * rowVectors + x] = (column[y] + Vector128.Create(8)) >> 4; }
            }
        }

        private readonly struct VectorDctKernel(int maximum) : IInverseDctKernel<Vector128<int>>
        {
            private readonly Vector128<int> upper = Vector128.Create(maximum);
            private readonly Vector128<int> lower = Vector128.Create(-maximum - 1);
            private readonly Vector128<uint> unsignedRange = Vector128.Create((uint)(maximum * 2 + 1));

            public void Transform4(Span<Vector128<int>> values)
            {
                Vector128<int> first = Round((values[0] + values[2]) * CosPiOverFour);
                Vector128<int> second = Round((values[0] - values[2]) * CosPiOverFour);
                Vector128<int> third = Round(values[1] * 1567 - values[3] * 3784);
                Vector128<int> fourth = Round(values[1] * 3784 + values[3] * 1567);
                Validate(first, second);
                Validate(third, fourth);
                values[0] = Clip(first + fourth);
                values[1] = Clip(second + third);
                values[2] = Clip(second - third);
                values[3] = Clip(first - fourth);
            }

            public void Rotate(Span<Vector128<int>> values, int a, int b, int angle, bool flip)
            {
                int cosine = Cosine(angle);
                int sine = Cosine(angle - 64);
                Vector128<int> left = values[a];
                Vector128<int> right = values[b];
                Vector128<int> first = Round(left * cosine - right * sine);
                Vector128<int> second = Round(left * sine + right * cosine);
                Validate(first, second);
                values[a] = flip ? second : first;
                values[b] = flip ? first : second;
            }

            public void Hadamard(Span<Vector128<int>> values, int a, int b, bool flip)
            {
                Vector128<int> first = values[a];
                Vector128<int> second = values[b];
                Vector128<int> sum = Clip(first + second);
                if (flip)
                {
                    values[a] = Clip(second - first);
                    values[b] = sum;
                }
                else
                {
                    values[a] = sum;
                    values[b] = Clip(first - second);
                }
            }

            private void Validate(Vector128<int> first, Vector128<int> second)
            {
                Vector128<uint> maximumOffset = Vector128.Max((first - lower).AsUInt32(), (second - lower).AsUInt32());
                if (Vector128.GreaterThanAny(maximumOffset, unsignedRange))
                {
                    throw new InvalidDataException("The AV1 transform intermediate exceeds its signed precision.");
                }
            }

            private Vector128<int> Clip(Vector128<int> value) => Vector128.Max(lower, Vector128.Min(upper, value));

            private static Vector128<int> Round(Vector128<int> value) => (value + Vector128.Create(2048)) >> 12;
        }
    }
}
