// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal static partial class Av1InverseTransform
    {
        private readonly struct ScalarDctKernel(int maximum) : IInverseDctKernel<int>
        {
            public void Transform4(Span<int> values) => Dct4(values, maximum);

            public void Rotate(Span<int> values, int a, int b, int angle, bool flip) =>
                Av1InverseTransform.Rotate(values, a, b, angle, flip, maximum);

            public void Hadamard(Span<int> values, int a, int b, bool flip) =>
                Av1InverseTransform.Hadamard(values, a, b, flip, maximum);
        }
    }
}
