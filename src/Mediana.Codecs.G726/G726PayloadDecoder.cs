// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.G726
{
    /// <summary>Decodes packed G.726 to PCM16, retaining predictor state across payloads.</summary>
    public class G726PayloadDecoder
    {
        private readonly G726Adpcm decoder;

        public G726PayloadDecoder(G726Configuration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            Configuration = configuration;
            decoder = new(configuration.BitsPerSample);
        }

        public G726Configuration Configuration { get; }

        /// <summary>Decodes complete codes or exactly the supplied sample count when there are final padding bits.</summary>
        public int Decode(ReadOnlySpan<byte> payload, Span<short> destination, int? sampleCount = null,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int capacity = Configuration.GetSampleCapacity(payload.Length);
            int samples = sampleCount ?? capacity;
            if ((uint)samples > (uint)capacity || Configuration.GetPayloadSize(samples) != payload.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleCount));
            }
            if (destination.Length < samples)
            {
                throw new ArgumentException("The destination is too short for the G.726 samples.", nameof(destination));
            }

            int codeBits = Configuration.BitsPerSample;
            int mask = (1 << codeBits) - 1;
            bool leastFirst = Configuration.Packing == G726Packing.LeastSignificantFirst;
            uint buffer = 0;
            int held = 0;
            int offset = 0;
            for (int sample = 0; sample < samples; sample++)
            {
                if ((sample & 2047) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                if (held < codeBits)
                {
                    uint next = payload[offset++];
                    buffer = leastFirst ? buffer | (next << held) : (buffer << 8) | next;
                    held += 8;
                }
                held -= codeBits;
                int code = leastFirst ? (int)buffer & mask : (int)(buffer >> held) & mask;
                if (leastFirst)
                {
                    buffer >>= codeBits;
                }
                destination[sample] = decoder.Decode(code);
            }
            return samples;
        }

        public void Reset() => decoder.Reset();
    }
}
