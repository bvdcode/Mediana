// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.Hevc
{
    internal static class SaoKernel
    {
        public static void Apply<T>(SaoParameters parameters, int depth, Span<T> output, ReadOnlySpan<T> current,
            ReadOnlySpan<T> first, ReadOnlySpan<T> second, int start, int end, int dx,
            ReadOnlySpan<bool> disabled, int cellWidth) where T : unmanaged, IBinaryInteger<T>
        {
            while (start < end)
            {
                int stop = end;
                if (!disabled.IsEmpty)
                {
                    int cell = start / cellWidth;
                    if (disabled[cell])
                    {
                        start = (cell + 1) * cellWidth;
                        continue;
                    }
                    int last = (end - 1) / cellWidth;
                    int next = cell + 1;
                    while (next <= last && !disabled[next])
                    {
                        next++;
                    }
                    stop = Math.Min(stop, next * cellWidth);
                }

                int length = stop - start;
                if (parameters.Type == 1)
                {
                    ApplyRun(parameters, depth, output.Slice(start, length), current.Slice(start, length), [], []);
                }
                else
                {
                    ApplyRun(parameters, depth, output.Slice(start, length), current.Slice(start, length),
                        first.Slice(start + dx, length), second.Slice(start - dx, length));
                }
                start = stop;
            }
        }

        private static void ApplyRun<T>(SaoParameters parameters, int depth, Span<T> output, ReadOnlySpan<T> current,
            ReadOnlySpan<T> first, ReadOnlySpan<T> second) where T : unmanaged, IBinaryInteger<T>
        {
            bool band = first.IsEmpty;
            int bandShift = depth - 5;
            int maximum = (1 << depth) - 1;
            int x = 0;
            if (Vector128.IsHardwareAccelerated && output.Length >= Vector128<T>.Count)
            {
                Vector128<T> class1 = Vector128.Create(T.CreateTruncating(band ? parameters.Band : -2));
                Vector128<T> class2 = Vector128.Create(T.CreateTruncating(band ? (parameters.Band + 1) & 31 : -1));
                Vector128<T> class3 = Vector128.Create(T.CreateTruncating(band ? (parameters.Band + 2) & 31 : 1));
                Vector128<T> class4 = Vector128.Create(T.CreateTruncating(band ? (parameters.Band + 3) & 31 : 2));
                Vector128<T> offset1 = Vector128.Create(T.CreateTruncating(parameters.First));
                Vector128<T> offset2 = Vector128.Create(T.CreateTruncating(parameters.Second));
                Vector128<T> offset3 = Vector128.Create(T.CreateTruncating(parameters.Third));
                Vector128<T> offset4 = Vector128.Create(T.CreateTruncating(parameters.Fourth));
                Vector128<T> sign = Vector128.Create(T.AllBitsSet >>> 1);
                Vector128<T> limit = Vector128.Create(T.CreateTruncating(maximum));
                ref T source = ref MemoryMarshal.GetReference(current);
                ref T target = ref MemoryMarshal.GetReference(output);
                ref T firstNeighbour = ref MemoryMarshal.GetReference(first);
                ref T secondNeighbour = ref MemoryMarshal.GetReference(second);
                for (; x <= output.Length - Vector128<T>.Count; x += Vector128<T>.Count)
                {
                    nuint index = (nuint)x;
                    Vector128<T> pixels = Vector128.LoadUnsafe(ref source, index);
                    Vector128<T> category;
                    if (band)
                    {
                        category = pixels >>> bandShift;
                    }
                    else
                    {
                        Vector128<T> a = Vector128.LoadUnsafe(ref firstNeighbour, index);
                        Vector128<T> b = Vector128.LoadUnsafe(ref secondNeighbour, index);
                        category = (Vector128.LessThan(pixels, a) + Vector128.LessThan(pixels, b)) -
                            (Vector128.GreaterThan(pixels, a) + Vector128.GreaterThan(pixels, b));
                    }
                    Vector128<T> offset = (Vector128.Equals(category, class1) & offset1) |
                        (Vector128.Equals(category, class2) & offset2) |
                        (Vector128.Equals(category, class3) & offset3) |
                        (Vector128.Equals(category, class4) & offset4);
                    Vector128<T> negative = Vector128.GreaterThan(offset, sign);
                    Vector128<T> increased = Vector128.AddSaturate(pixels, offset & ~negative);
                    Vector128<T> clipped = Vector128.SubtractSaturate(increased, (Vector128<T>.Zero - offset) & negative);
                    Vector128.Min(clipped, limit).StoreUnsafe(ref target, index);
                }
            }
            for (; x < output.Length; x++)
            {
                int sample = int.CreateTruncating(current[x]);
                int category = band
                    ? ((sample >> bandShift) - parameters.Band) & 31
                    : Math.Sign(sample - int.CreateTruncating(first[x])) + Math.Sign(sample - int.CreateTruncating(second[x]));
                int offset = band ? (category < 4 ? parameters.Offset(category + 1) : 0) : category switch
                {
                    -2 => parameters.First,
                    -1 => parameters.Second,
                    1 => parameters.Third,
                    2 => parameters.Fourth,
                    _ => 0
                };
                output[x] = T.CreateTruncating(Math.Clamp(sample + offset, 0, maximum));
            }
        }
    }
}
