// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.G726
{
    /// <summary>Encodes PCM16 to packed G.726, retaining predictor state across payloads.</summary>
    public class G726PayloadEncoder
    {
        private readonly G726Adpcm encoder;

        public G726PayloadEncoder(G726Configuration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            Configuration = configuration;
            encoder = new(configuration.BitsPerSample);
        }

        public G726Configuration Configuration { get; }

        /// <summary>Encodes one payload. For RTP, submit a multiple of the configuration's packing group.</summary>
        /// <remarks>A partial final byte is zero padded. Pass the original sample count to decoders of such payloads.</remarks>
        public int Encode(ReadOnlySpan<short> samples, Span<byte> payload, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int bytes = Configuration.GetPayloadSize(samples.Length);
            if (payload.Length < bytes)
            {
                throw new ArgumentException("The destination is too short for the G.726 payload.", nameof(payload));
            }

            int codeBits = Configuration.BitsPerSample;
            bool leastFirst = Configuration.Packing == G726Packing.LeastSignificantFirst;
            uint buffer = 0;
            int held = 0;
            int offset = 0;
            for (int sample = 0; sample < samples.Length; sample++)
            {
                if ((sample & 2047) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                uint code = (uint)encoder.Encode(samples[sample]);
                buffer = leastFirst ? buffer | (code << held) : (buffer << codeBits) | code;
                held += codeBits;
                if (held >= 8)
                {
                    held -= 8;
                    if (leastFirst)
                    {
                        payload[offset++] = (byte)buffer;
                        buffer >>= 8;
                    }
                    else
                    {
                        payload[offset++] = (byte)(buffer >> held);
                    }
                }
            }
            if (held != 0)
            {
                payload[offset++] = (byte)(leastFirst ? buffer : buffer << (8 - held));
            }
            return offset;
        }

        public void Reset() => encoder.Reset();
    }
}
