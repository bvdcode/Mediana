// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.G722
{
    /// <summary>Stateful G.722 payload encoding without per-call allocations.</summary>
    public class G722PayloadEncoder(G722Configuration configuration)
    {
        private readonly G722Subbands subbands = new();

        public G722Configuration Configuration { get; } = configuration ?? throw new ArgumentNullException(nameof(configuration));

        /// <summary>Encodes one payload. An odd wideband sample count pads its last pair with zero.</summary>
        public int Encode(ReadOnlySpan<short> samples, Span<byte> payload, CancellationToken cancellationToken = default) =>
            Encode(samples, default, null, payload, cancellationToken);

        internal int Encode(ReadOnlySpan<short> pcm16, ReadOnlySpan<float> pcm32, short? leading,
            Span<byte> payload, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int samples = checked(pcm16.Length + pcm32.Length + (leading.HasValue ? 1 : 0));
            int size = Configuration.GetPayloadSize(samples);
            if (payload.Length < size)
            {
                throw new ArgumentException("The destination is too short for the G.722 payload.", nameof(payload));
            }
            bool narrowband = Configuration.SamplesPerCode == 1;
            int codeBits = Configuration.BitsPerCode;
            int unusedBits = 8 - codeBits;
            uint bits = 0;
            int pendingBits = 0;
            int index = 0;
            int written = 0;
            int step = Configuration.SamplesPerCode;
            if (leading is short first)
            {
                short second = narrowband || samples == 1 ? (short)0 : ReadSample(pcm16, pcm32, 0);
                WriteCode(subbands.Encode(first, second, narrowband), payload, codeBits, unusedBits, ref written, ref bits, ref pendingBits);
                index = step - 1;
                samples--;
            }
            for (; index < samples; index += step)
            {
                if ((index & 2047) < step)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                short firstSample = ReadSample(pcm16, pcm32, index);
                short secondSample = !narrowband && index + 1 < samples ? ReadSample(pcm16, pcm32, index + 1) : (short)0;
                WriteCode(subbands.Encode(firstSample, secondSample, narrowband), payload, codeBits, unusedBits, ref written, ref bits, ref pendingBits);
            }
            if (pendingBits != 0)
            {
                payload[written++] = (byte)bits;
            }
            return written;
        }

        internal static short ReadSample(ReadOnlySpan<short> pcm16, ReadOnlySpan<float> pcm32, int index)
        {
            if (!pcm16.IsEmpty)
            {
                return pcm16[index];
            }
            float value = pcm32[index];
            if (!float.IsFinite(value))
            {
                throw new InvalidDataException("G.722 encoding requires finite PCM samples.");
            }
            return (short)Math.Clamp(MathF.Round(Math.Clamp(value, -1, 1) * 32768f), short.MinValue, short.MaxValue);
        }

        public void Reset() => subbands.Reset();

        private void WriteCode(int code, Span<byte> output, int codeBits, int unusedBits, ref int written, ref uint bits, ref int pendingBits)
        {
            int reduced = code >> unusedBits;
            switch (Configuration.Packing)
            {
                case G722Packing.OctetAligned:
                    output[written++] = (byte)(reduced << unusedBits);
                    break;
                case G722Packing.RightAligned:
                    output[written++] = (byte)reduced;
                    break;
                case G722Packing.Packed:
                    bits |= (uint)reduced << pendingBits;
                    pendingBits += codeBits;
                    if (pendingBits >= 8)
                    {
                        output[written++] = (byte)bits;
                        bits >>= 8;
                        pendingBits -= 8;
                    }
                    break;
                default:
                    throw new InvalidOperationException("The G.722 packing is invalid.");
            }
        }
    }
}
