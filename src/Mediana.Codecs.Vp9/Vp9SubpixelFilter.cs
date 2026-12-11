// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Mediana.Codecs.Vp9
{
    internal static partial class Vp9SubpixelFilter
    {
        private const int TapCount = 8;
        private const int Center = 3;
        private const int FractionBits = 4;
        private const int PhaseMask = (1 << FractionBits) - 1;
        private const int FilterBits = 7;
        private const int Rounding = 1 << (FilterBits - 1);

        internal static void Horizontal<T>(ReadOnlySpan<T> source, Span<T> output, int position, int step,
            ReadOnlySpan<short> filters, int maximum) where T : unmanaged, IBinaryInteger<T>
        {
            if (step != 1 << FractionBits)
            {
                for (int column = 0; column < output.Length; column++, position += step)
                {
                    int center = position >> FractionBits;
                    int phase = position & PhaseMask;
                    if (phase == 0)
                    {
                        output[column] = source[Math.Clamp(center, 0, source.Length - 1)];
                        continue;
                    }
                    int start = center - Center;
                    ReadOnlySpan<short> taps = filters.Slice(phase * TapCount, TapCount);
                    output[column] = start >= 0 && start <= source.Length - TapCount
                        ? FilterSample(source, start, 1, taps, maximum)
                        : FilterClamped(source, start, taps, maximum);
                }
                return;
            }

            int first = position >> FractionBits;
            int fixedPhase = position & PhaseMask;
            if (fixedPhase == 0)
            {
                CopyClamped(source, output, first);
                return;
            }

            first -= Center;
            ReadOnlySpan<short> coefficients = filters.Slice(fixedPhase * TapCount, TapCount);
            int begin = Math.Clamp(-first, 0, output.Length);
            int end = Math.Clamp(source.Length - first - TapCount + 1, begin, output.Length);
            for (int column = 0; column < begin; column++)
            {
                output[column] = FilterClamped(source, first + column, coefficients, maximum);
            }
            if (begin < end)
            {
                ApplyInterior(source[(first + begin)..], output[begin..end], 1, coefficients, maximum);
            }
            for (int column = end; column < output.Length; column++)
            {
                output[column] = FilterClamped(source, first + column, coefficients, maximum);
            }
        }

        internal static void Vertical<T>(ReadOnlySpan<T> input, Span<T> output, int position, int maximum,
            ReadOnlySpan<short> filters) where T : unmanaged, IBinaryInteger<T>
        {
            int width = output.Length;
            int first = (position >> FractionBits) * width;
            int phase = position & PhaseMask;
            if (phase == 0)
            {
                input.Slice(first + Center * width, width).CopyTo(output);
                return;
            }
            ApplyInterior(input[first..], output, width, filters.Slice(phase * TapCount, TapCount), maximum);
        }

        internal static void CopyClamped<T>(ReadOnlySpan<T> source, Span<T> output, int start)
        {
            int begin = Math.Clamp(-start, 0, output.Length);
            int end = Math.Clamp(source.Length - start, begin, output.Length);
            if (begin != 0)
            {
                output[..begin].Fill(source[0]);
            }
            if (begin < end)
            {
                source.Slice(start + begin, end - begin).CopyTo(output[begin..end]);
            }
            if (end < output.Length)
            {
                output[end..].Fill(source[^1]);
            }
        }

        private static void ApplyInterior<T>(ReadOnlySpan<T> source, Span<T> output, int tapStep,
            ReadOnlySpan<short> coefficients, int maximum) where T : unmanaged, IBinaryInteger<T>
        {
            source = source[..(output.Length + (TapCount - 1) * tapStep)];
            int column = 0;
            if (Sse2.IsSupported && (typeof(T) == typeof(byte) || typeof(T) == typeof(ushort)))
            {
                column = ApplyX86(source, output, tapStep, coefficients, maximum);
            }
            else if (Vector128.IsHardwareAccelerated && (typeof(T) == typeof(byte) || typeof(T) == typeof(ushort)))
            {
                ref T samples = ref MemoryMarshal.GetReference(source);
                ref T destination = ref MemoryMarshal.GetReference(output);
                Vector128<int> limit = Vector128.Create(maximum);
                for (; column <= output.Length - Vector128<int>.Count; column += Vector128<int>.Count)
                {
                    Vector128<int> sum = Vector128.Create(Rounding);
                    for (int tap = 0; tap < TapCount; tap++)
                    {
                        sum += LoadFour(ref samples, column + tap * tapStep) * coefficients[tap];
                    }
                    Vector128<int> result = Vector128.Min(Vector128.Max(sum >> FilterBits, Vector128<int>.Zero), limit);
                    StoreFour(ref destination, column, result);
                }
            }
            for (; column < output.Length; column++)
            {
                output[column] = FilterSample(source, column, tapStep, coefficients, maximum);
            }
        }

        private static T FilterSample<T>(ReadOnlySpan<T> source, int start, int tapStep,
            ReadOnlySpan<short> coefficients, int maximum) where T : unmanaged, IBinaryInteger<T>
        {
            int sum = Rounding;
            for (int tap = 0; tap < TapCount; tap++)
            {
                sum += int.CreateTruncating(source[start + tap * tapStep]) * coefficients[tap];
            }
            return T.CreateTruncating(Math.Clamp(sum >> FilterBits, 0, maximum));
        }

        private static T FilterClamped<T>(ReadOnlySpan<T> source, int start, ReadOnlySpan<short> coefficients,
            int maximum) where T : unmanaged, IBinaryInteger<T>
        {
            int sum = Rounding;
            for (int tap = 0; tap < TapCount; tap++)
            {
                sum += int.CreateTruncating(source[Math.Clamp(start + tap, 0, source.Length - 1)]) * coefficients[tap];
            }
            return T.CreateTruncating(Math.Clamp(sum >> FilterBits, 0, maximum));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector128<int> LoadFour<T>(ref T samples, int offset)
        {
            ref T start = ref Unsafe.Add(ref samples, offset);
            if (typeof(T) == typeof(byte))
            {
                uint bytes = Unsafe.ReadUnaligned<uint>(ref Unsafe.As<T, byte>(ref start));
                return Vector128.WidenLower(Vector128.WidenLower(Vector128.CreateScalar(bytes).AsByte())).AsInt32();
            }
            Vector64<ushort> words = Vector64.LoadUnsafe(ref Unsafe.As<T, ushort>(ref start));
            return Vector128.WidenLower(words.ToVector128Unsafe()).AsInt32();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void StoreFour<T>(ref T samples, int offset, Vector128<int> values)
        {
            ref T start = ref Unsafe.Add(ref samples, offset);
            Vector128<ushort> words = Vector128.Narrow(values.AsUInt32(), Vector128<uint>.Zero);
            if (typeof(T) == typeof(byte))
            {
                uint bytes = Vector128.Narrow(words, Vector128<ushort>.Zero).AsUInt32().ToScalar();
                Unsafe.WriteUnaligned(ref Unsafe.As<T, byte>(ref start), bytes);
                return;
            }
            words.GetLower().StoreUnsafe(ref Unsafe.As<T, ushort>(ref start));
        }
    }
}
