// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Audio;

namespace Mediana.Processing.Audio
{
    internal static class PcmFloatConverter
    {
        private const int SamplesPerBlock = 4096;
        private const float Scale8 = 1f / 128;
        private const float Scale16 = 1f / 32768;
        private const float Scale32 = 1f / 2147483648;

        internal static void Interleave(AudioFrame? left, int leftOffset, AudioFrame? right, int rightOffset,
            Span<byte> destination, CancellationToken token)
        {
            Span<float> output = MemoryMarshal.Cast<byte, float>(destination);
            int length = output.Length / 2;
            int i = 0;
            if (Vector128.IsHardwareAccelerated && length >= Vector256<float>.Count)
            {
                ReadOnlySpan<byte> a = left is null ? default : left.GetPlane(0).Span;
                ReadOnlySpan<byte> b = right is null ? default : right.GetPlane(0).Span;
                Vector256<int> order = Vector256.Create(0, 4, 1, 5, 2, 6, 3, 7);
                for (; i <= length - Vector256<float>.Count; i += Vector256<float>.Count)
                {
                    if ((i & (SamplesPerBlock - 1)) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    Vector256<float> l = ReadChannel(a, left?.Format, leftOffset + i);
                    Vector256<float> r = ReadChannel(b, right?.Format, rightOffset + i);
                    Vector256.Shuffle(Vector256.Create(l.GetLower(), r.GetLower()), order).CopyTo(output[(2 * i)..]);
                    Vector256.Shuffle(Vector256.Create(l.GetUpper(), r.GetUpper()), order).CopyTo(output[(2 * i + Vector256<float>.Count)..]);
                }
            }
            for (; i < length; i++)
            {
                if ((i & (SamplesPerBlock - 1)) == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
                output[2 * i] = MonoSample(left, leftOffset + i);
                output[2 * i + 1] = MonoSample(right, rightOffset + i);
            }
        }

        private static Vector256<float> ReadChannel(ReadOnlySpan<byte> data, AudioFormat? format, int offset) =>
            format is null ? Vector256<float>.Zero : ReadEight(data[(offset * format.BytesPerSample)..], format.SampleFormat);

        private static float MonoSample(AudioFrame? frame, int sample)
        {
            float value = frame is null ? 0 : (float)PcmSampleAccess.Read(frame, sample, 0);
            if (!float.IsFinite(value))
            {
                throw new InvalidDataException("The PCM sample exceeds finite float32 storage.");
            }
            return value;
        }

        public static void Convert(ReadOnlySpan<byte> input, AudioFormat format, Span<float> output, int planes, CancellationToken token)
        {
            int length = output.Length / planes;
            int first = 0;
            if (Vector256.IsHardwareAccelerated && planes <= 2)
            {
                int step = Vector256<float>.Count / planes;
                for (; first <= length - step; first += step)
                {
                    if ((first & (SamplesPerBlock - 1)) == 0)
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    ReadOnlySpan<byte> source = input[(first * planes * format.BytesPerSample)..];
                    Vector256<float> values = ReadEight(source, format.SampleFormat);
                    if (planes == 1)
                    {
                        values.CopyTo(output[first..]);
                    }
                    else
                    {
                        Vector256<float> planar = Vector256.Shuffle(values, Vector256.Create(0, 2, 4, 6, 1, 3, 5, 7));
                        planar.GetLower().CopyTo(output[first..]);
                        planar.GetUpper().CopyTo(output[(first + length)..]);
                    }
                }
            }
            if (first == length)
            {
                return;
            }
            switch (format.SampleFormat)
            {
                case AudioSampleFormat.Unsigned8:
                    ConvertSamples(input, output, first, planes, 128, Scale8, token);
                    break;
                case AudioSampleFormat.Signed16:
                    ConvertSamples(MemoryMarshal.Cast<byte, short>(input), output, first, planes, 0, Scale16, token);
                    break;
                case AudioSampleFormat.Signed32:
                    ConvertSamples(MemoryMarshal.Cast<byte, int>(input), output, first, planes, 0, Scale32, token);
                    break;
                case AudioSampleFormat.Float32:
                    ConvertSamples(MemoryMarshal.Cast<byte, float>(input), output, first, planes, 0, 1, token);
                    break;
                case AudioSampleFormat.Float64:
                    ConvertSamples(MemoryMarshal.Cast<byte, double>(input), output, first, planes, 0, 1, token);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(format));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector256<float> ReadEight(ReadOnlySpan<byte> input, AudioSampleFormat format)
        {
            Vector256<float> result;
            switch (format)
            {
                case AudioSampleFormat.Unsigned8:
                    Vector64<byte> bytes = Vector64.Create(input);
                    Vector128<short> words = Vector128.WidenLower(Vector128.Create(bytes, Vector64<byte>.Zero)).AsInt16();
                    return Expand(words - Vector128.Create((short)128)) * Scale8;
                case AudioSampleFormat.Signed16:
                    return Expand(Vector128.Create(MemoryMarshal.Cast<byte, short>(input))) * Scale16;
                case AudioSampleFormat.Signed32:
                    return Vector256.ConvertToSingle(Vector256.Create(MemoryMarshal.Cast<byte, int>(input))) * Scale32;
                case AudioSampleFormat.Float32:
                    result = Vector256.Create(MemoryMarshal.Cast<byte, float>(input));
                    break;
                case AudioSampleFormat.Float64:
                    ReadOnlySpan<double> doubles = MemoryMarshal.Cast<byte, double>(input);
                    result = Vector256.Narrow(Vector256.Create(doubles), Vector256.Create(doubles[Vector256<double>.Count..]));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(format));
            }
            if (!Vector256.LessThanOrEqualAll(Vector256.Abs(result), Vector256.Create(float.MaxValue)))
            {
                throw new InvalidDataException("The PCM sample exceeds finite float32 storage.");
            }
            return result;
        }

        private static Vector256<float> Expand(Vector128<short> words) =>
            Vector256.ConvertToSingle(Vector256.WidenLower(Vector256.Create(words, Vector128<short>.Zero)));

        private static void ConvertSamples<T>(ReadOnlySpan<T> input, Span<float> output, int first, int planes, float bias, float scale,
            CancellationToken token) where T : unmanaged, INumberBase<T>
        {
            int length = output.Length / planes;
            for (int plane = 0; plane < planes; plane++)
            {
                Span<float> destination = output.Slice(plane * length, length);
                for (int start = first; start < length;)
                {
                    token.ThrowIfCancellationRequested();
                    int end = start + Math.Min(SamplesPerBlock, length - start);
                    for (int i = start, offset = start * planes + plane; i < end; i++, offset += planes)
                    {
                        float sample = (float.CreateTruncating(input[offset]) - bias) * scale;
                        if (!float.IsFinite(sample))
                        {
                            throw new InvalidDataException("The PCM sample exceeds finite float32 storage.");
                        }
                        destination[i] = sample;
                    }
                    start = end;
                }
            }
        }
    }
}
