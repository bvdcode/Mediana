// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Alac
{
    internal static class AlacPacketEncoder
    {
        private const int Shift = 7;
        private const int RiceFactor = 4;

        internal static int MaximumBytes(AlacConfiguration configuration, int length)
        {
            if (AllowsRaw(configuration))
            {
                return checked(length * configuration.ChannelCount * (configuration.BitDepth / 8) + (length == configuration.FrameLength ? 4 : 8));
            }
            int highSampleBits = configuration.BitDepth - 8 + configuration.ChannelCount - 1;
            int escapeBits = 9 + highSampleBits;
            int zeroRunEscapeBits = 9 + 16;
            int bitsPerSample = 8 + escapeBits + zeroRunEscapeBits;
            return checked((length * configuration.ChannelCount * bitsPerSample + 7) / 8 + 32);
        }

        internal static int Encode(ReadOnlySpan<byte> pcm, int length, AlacConfiguration config, Span<int> workspace,
            Span<byte> destination, CancellationToken token)
        {
            int channels = config.ChannelCount;
            int lowBits = config.BitDepth == 32 ? 8 : 0;
            Span<int> planes = workspace[..(length * channels)];
            Span<int> residual = workspace.Slice(length * channels, length);
            LoadPlanes(pcm, planes, length, channels, lowBits);
            bool mix = channels == 2 && MixIfSmaller(planes[..length], planes[length..]);
            Span<int> orders = stackalloc int[2];
            int precision = config.BitDepth - lowBits + channels - 1;
            MsbBitWriter bits = new(destination);
            WriteElement(ref bits, config, length, lowBits / 8, raw: false);
            bits.Write(mix ? 1u : 0, 8);
            bits.Write(mix ? 1u : 0, 8);
            Span<short> coefficients = stackalloc short[2];
            for (int channel = 0; channel < channels; channel++)
            {
                orders[channel] = ChooseOrder(planes.Slice(channel * length, length));
                Span<short> predictor = coefficients[..orders[channel]];
                Initialize(predictor);
                bits.Write(0, 4);
                bits.Write(Shift, 4);
                bits.Write(RiceFactor, 3);
                bits.Write((uint)orders[channel], 5);
                foreach (short coefficient in predictor) { bits.WriteSigned(coefficient, 16); }
            }
            if (lowBits != 0)
            {
                foreach (int sample in MemoryMarshal.Cast<byte, int>(pcm))
                {
                    bits.Write((byte)sample, 8);
                }
            }
            for (int channel = 0; channel < channels && !bits.Full; channel++)
            {
                Span<short> predictor = coefficients[..orders[channel]];
                Initialize(predictor);
                AlacPrediction.Subtract(planes.Slice(channel * length, length), residual, predictor, precision, Shift, token);
                AlacResidual.Write(ref bits, residual, config, precision, RiceFactor, token);
            }
            bits.Write(7, 3);
            int written = bits.FinishByteAligned();
            if (!AllowsRaw(config))
            {
                if (written == 0) { throw new InvalidOperationException("The ALAC packet exceeds its reserved storage."); }
                return written;
            }
            if (written > 0 && written < destination.Length) { return written; }

            bits = new(destination);
            WriteElement(ref bits, config, length, 0, raw: true);
            if (config.BitDepth == 16)
            {
                foreach (short sample in MemoryMarshal.Cast<byte, short>(pcm)) { bits.WriteSigned(sample, 16); }
            }
            else
            {
                foreach (int sample in MemoryMarshal.Cast<byte, int>(pcm)) { bits.WriteSigned(sample, 32); }
            }
            bits.Write(7, 3);
            int rawLength = bits.FinishByteAligned();
            if (rawLength == 0) { throw new InvalidOperationException("The ALAC raw packet exceeds its reserved storage."); }
            return rawLength;
        }

        private static bool AllowsRaw(AlacConfiguration config) => config.BitDepth != 32 || config.ChannelCount == 1;

        private static void WriteElement(ref MsbBitWriter bits, AlacConfiguration config, int length, int lowBytes, bool raw)
        {
            bits.Write((uint)(config.ChannelCount - 1), 3);
            bits.Write(0, 16);
            bool partial = length != config.FrameLength;
            bits.Write(partial ? 1u : 0, 1);
            bits.Write((uint)lowBytes, 2);
            bits.Write(raw ? 1u : 0, 1);
            if (partial) { bits.Write((uint)length, 32); }
        }

        private static void LoadPlanes(ReadOnlySpan<byte> pcm, Span<int> planes, int length, int channels, int lowBits)
        {
            if (lowBits == 0)
            {
                ReadOnlySpan<short> samples = MemoryMarshal.Cast<byte, short>(pcm);
                for (int channel = 0; channel < channels; channel++)
                {
                    Span<int> plane = planes.Slice(channel * length, length);
                    for (int i = 0; i < length; i++) { plane[i] = samples[i * channels + channel]; }
                }
            }
            else
            {
                ReadOnlySpan<int> samples = MemoryMarshal.Cast<byte, int>(pcm);
                for (int channel = 0; channel < channels; channel++)
                {
                    Span<int> plane = planes.Slice(channel * length, length);
                    for (int i = 0; i < length; i++) { plane[i] = samples[i * channels + channel] >> lowBits; }
                }
            }
        }

        private static bool MixIfSmaller(Span<int> left, Span<int> right)
        {
            long direct = 0;
            long mixed = 0;
            int previousLeft = 0;
            int previousRight = 0;
            for (int i = 0; i < left.Length; i++)
            {
                int a = left[i] - previousLeft;
                int b = right[i] - previousRight;
                direct += Math.Abs(a) + Math.Abs(b);
                mixed += Math.Abs((a + b) >> 1) + Math.Abs(a - b);
                previousLeft = left[i];
                previousRight = right[i];
            }
            if (mixed >= direct) { return false; }
            for (int i = 0; i < left.Length; i++)
            {
                int difference = left[i] - right[i];
                left[i] = right[i] + (difference >> 1);
                right[i] = difference;
            }
            return true;
        }

        private static int ChooseOrder(ReadOnlySpan<int> samples)
        {
            long direct = Math.Abs(samples[0]);
            long first = direct + 16;
            long second = direct + 32;
            int previous = samples[0];
            int previousDifference = 0;
            for (int i = 1; i < samples.Length; i++)
            {
                int current = samples[i];
                int difference = current - previous;
                direct += Math.Abs(current);
                first += Math.Abs(difference);
                second += Math.Abs(i <= 2 ? difference : difference - previousDifference);
                previous = current;
                previousDifference = difference;
            }
            if (samples.Length > 2 && second < first && second < direct) { return 2; }
            return samples.Length > 1 && first < direct ? 1 : 0;
        }

        private static void Initialize(Span<short> coefficients)
        {
            if (coefficients.Length == 1) { coefficients[0] = 1 << Shift; }
            if (coefficients.Length == 2)
            {
                coefficients[0] = 2 << Shift;
                coefficients[1] = -(1 << Shift);
            }
        }
    }
}
