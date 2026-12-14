// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Pcm
{
    /// <summary>Packetizes interleaved PCM16 as G.711. Packet size is in samples per channel. The last packet is unpadded.</summary>
    public class G711EncoderFactory : IAudioEncoderFactory
    {
        private readonly G711 law;
        private readonly int samplesPerPacket;

        public G711EncoderFactory(G711 law, int samplesPerPacket)
        {
            ArgumentNullException.ThrowIfNull(law);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samplesPerPacket);
            this.law = law;
            this.samplesPerPacket = samplesPerPacket;
        }

        public string CodecId => WaveCompressedAudioConfiguration.GetCodecId(law.Encoding);
        public string ImplementationId => $"mediana.{CodecId}.encoder";

        public IMediaEncoder<AudioFrame> Create(AudioFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            if (format.Layout != AudioStorageLayout.Interleaved || format.SampleFormat != AudioSampleFormat.Signed16)
            {
                throw new NotSupportedException("G.711 encoding requires signed interleaved PCM16.");
            }
            G711Configuration configuration = new(law.Encoding, format.SampleRate, format.Channels.Count);
            TimeBase clock = TimeBase.Common(timeBase, new TimeBase(1, format.SampleRate));
            EncodedStreamInfo stream = configuration.CreateStreamInfo(clock, streamIndex);
            return new G711Encoder(law, format, samplesPerPacket, stream, allocator);
        }
    }
}
