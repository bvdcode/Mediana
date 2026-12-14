// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Pcm
{
    /// <summary>Stateless ITU-T G.711 companding of individual samples or interleaved PCM blocks.</summary>
    public class G711
    {
        private const int CancellationInterval = 4096;
        private readonly short[] samples = new short[256];
        private readonly float[] normalized = new float[256];
        private readonly byte[] codes;
        private readonly int shift;

        public static G711 ALaw { get; } = new(WaveCompressedAudioEncoding.ALaw);
        public static G711 MuLaw { get; } = new(WaveCompressedAudioEncoding.MuLaw);

        private G711(WaveCompressedAudioEncoding encoding)
        {
            Encoding = encoding;
            bool alaw = encoding == WaveCompressedAudioEncoding.ALaw;
            shift = alaw ? 4 : 2;
            codes = new byte[1 << (16 - shift)];
            for (int magnitude = 0; magnitude < codes.Length / 2; magnitude++)
            {
                int code = alaw ? EncodeALaw(magnitude) : EncodeMuLaw(magnitude);
                codes[magnitude] = (byte)code;
                codes[^(magnitude + 1)] = (byte)(code ^ 0x80);
            }
            for (int i = 0; i < samples.Length; i++)
            {
                int code = i ^ (alaw ? 0x55 : 0x7f);
                int segment = (code >> 4) & 7;
                int midpoint = ((code & 15) << 4) + 8;
                int amplitude = alaw
                    ? segment == 0 ? midpoint : (midpoint + 256) << (segment - 1)
                    : ((((code & 15) << 3) + 132) << segment) - 132;
                samples[i] = (short)((code & 0x80) == 0 ? -amplitude : amplitude);
                normalized[i] = samples[i] / 32768f;
            }
        }

        public WaveCompressedAudioEncoding Encoding { get; }

        public byte Encode(short sample) => codes[(ushort)sample >> shift];

        public short Decode(byte code) => samples[code];

        /// <summary>Writes one octet per signed PCM16 sample. Source and destination must be disjoint.</summary>
        public void Encode(ReadOnlySpan<short> source, Span<byte> destination, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, source.Length);
            if (MemoryMarshal.AsBytes(source).Overlaps(destination))
            {
                throw new ArgumentException("The G.711 buffers must not overlap.", nameof(destination));
            }
            cancellationToken.ThrowIfCancellationRequested();
            int offset = 0;
            while (offset < source.Length)
            {
                int end = offset + Math.Min(source.Length - offset, CancellationInterval);
                for (; offset < end; offset++)
                {
                    destination[offset] = codes[(ushort)source[offset] >> shift];
                }
                cancellationToken.ThrowIfCancellationRequested();
            }
        }

        public void Decode(ReadOnlySpan<byte> source, Span<short> destination, CancellationToken cancellationToken = default) =>
            Expand(source, destination, samples, cancellationToken);

        /// <summary>Expands codes to the exact signed PCM16 values divided by 32768.</summary>
        public void DecodeFloat(ReadOnlySpan<byte> source, Span<float> destination, CancellationToken cancellationToken = default) =>
            Expand(source, destination, normalized, cancellationToken);

        private static void Expand<T>(ReadOnlySpan<byte> source, Span<T> destination, T[] table, CancellationToken token) where T : unmanaged
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(destination.Length, source.Length);
            if (source.Overlaps(MemoryMarshal.AsBytes(destination)))
            {
                throw new ArgumentException("The G.711 buffers must not overlap.", nameof(destination));
            }
            token.ThrowIfCancellationRequested();
            int offset = 0;
            while (offset < source.Length)
            {
                int end = offset + Math.Min(source.Length - offset, CancellationInterval);
                for (; offset < end; offset++)
                {
                    destination[offset] = table[source[offset]];
                }
                token.ThrowIfCancellationRequested();
            }
        }

        private static int EncodeALaw(int magnitude)
        {
            int exponent = Math.Max(0, BitOperations.Log2((uint)magnitude) - 3);
            int mantissa = magnitude >> Math.Max(0, exponent - 1);
            return 0xd5 ^ ((exponent << 4) | (mantissa & 15));
        }

        private static int EncodeMuLaw(int magnitude)
        {
            int biased = Math.Min(8191, magnitude + 33);
            int exponent = BitOperations.Log2((uint)biased) - 5;
            return 0xff ^ ((exponent << 4) | ((biased >> (exponent + 1)) & 15));
        }
    }
}
