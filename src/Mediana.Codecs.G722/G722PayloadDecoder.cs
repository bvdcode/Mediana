// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.G722
{
    /// <summary>Stateful G.722 payload decoding without per-call allocations.</summary>
    public class G722PayloadDecoder(G722Configuration configuration)
    {
        private readonly G722Subbands subbands = new();

        public G722Configuration Configuration { get; } = configuration ?? throw new ArgumentNullException(nameof(configuration));

        /// <summary>Decodes one payload. Supply its sample count when the final code or packed byte is padded.</summary>
        public int Decode(ReadOnlySpan<byte> payload, Span<short> pcm, int? sampleCount = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int samples = sampleCount ?? Configuration.GetSampleCapacity(payload.Length);
            if (Configuration.GetPayloadSize(samples) != payload.Length)
            {
                throw new InvalidDataException("The G.722 sample count does not match the payload length.");
            }
            if (pcm.Length < samples)
            {
                throw new ArgumentException("The destination is too short for the decoded G.722 samples.", nameof(pcm));
            }

            int codeBits = Configuration.BitsPerCode;
            int lowBits = codeBits - 2;
            int step = Configuration.SamplesPerCode;
            ReadOnlySpan<short> low = lowBits switch
            {
                4 => G722Quantization.Low4,
                5 => G722Quantization.Low5,
                6 => G722Quantization.Low6,
                _ => throw new InvalidOperationException("The G.722 code width is invalid.")
            };
            bool narrowband = step == 1;
            int codeMask = (1 << codeBits) - 1;
            int offset = 0;
            int bits = 0;
            int buffered = 0;
            for (int index = 0; index < samples; index += step)
            {
                if ((index & 2047) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                int code = Configuration.Packing switch
                {
                    G722Packing.OctetAligned => payload[offset++] >> (8 - codeBits),
                    G722Packing.RightAligned => payload[offset++] & codeMask,
                    G722Packing.Packed => ReadPackedCode(payload, codeBits, codeMask, ref offset, ref bits, ref buffered),
                    _ => throw new InvalidOperationException("The G.722 packing is invalid.")
                };
                subbands.Decode(code, lowBits, low, narrowband, out short first, out short second);
                pcm[index] = first;
                if (!narrowband && index + 1 < samples)
                {
                    pcm[index + 1] = second;
                }
            }
            return samples;
        }

        public void Reset() => subbands.Reset();

        private static int ReadPackedCode(ReadOnlySpan<byte> payload, int codeBits, int mask, ref int offset, ref int bits, ref int buffered)
        {
            if (buffered < codeBits)
            {
                bits |= payload[offset++] << buffered;
                buffered += 8;
            }
            int code = bits & mask;
            bits >>= codeBits;
            buffered -= codeBits;
            return code;
        }
    }
}
