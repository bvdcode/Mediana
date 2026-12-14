// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G722
{
    /// <summary>Decodes consecutive G.722 payloads or compressed WAVE into mono PCM16.</summary>
    public class G722DecoderFactory : IAudioDecoderFactory, IStreamMetadataReader
    {
        public string ImplementationId => "mediana.g722";
        public string CodecId => G722Configuration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            _ = G722Configuration.ReadStream(stream, out string? reason);
            return reason;
        }

        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            G722Configuration configuration = G722Configuration.ReadStream(stream, out string? reason)
                ?? throw new NotSupportedException(reason);
            return new G722Decoder(stream.StreamIndex, configuration, allocator);
        }

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            G722Configuration? configuration = G722Configuration.ReadStream(stream, out _);
            return configuration is null ? null : new AudioStreamMetadata(configuration.SampleRate, 1, channelOrder: ["mono"]);
        }
    }
}
