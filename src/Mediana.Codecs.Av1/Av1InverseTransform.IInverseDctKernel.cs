// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal static partial class Av1InverseTransform
    {
        private interface IInverseDctKernel<T> where T : unmanaged
        {
            void Transform4(Span<T> values);
            void Rotate(Span<T> values, int a, int b, int angle, bool flip);
            void Hadamard(Span<T> values, int a, int b, bool flip);
        }
    }
}
