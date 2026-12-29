// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Buffers;

namespace Mediana.Codecs.Hevc
{
    internal class DiscardingArrayPool<T> : ArrayPool<T>
    {
        public static new DiscardingArrayPool<T> Shared { get; } = new();

        public override T[] Rent(int minimumLength)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(minimumLength);
            return GC.AllocateUninitializedArray<T>(minimumLength);
        }

        public override void Return(T[] array, bool clearArray = false)
        {
            ArgumentNullException.ThrowIfNull(array);
        }
    }
}
