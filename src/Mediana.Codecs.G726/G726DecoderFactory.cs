// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G726
{
    /// <summary>Decodes G.726 payloads or WAVE audio into mono PCM16.</summary>
    public class G726DecoderFactory : IAudioDecoderFactory, IStreamMetadataReader
    {
        public string ImplementationId => "mediana.g726";
        public string CodecId => G726Configuration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            _ = G726Configuration.ReadStream(stream, out string? reason);
            return reason;
        }

        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            G726Configuration configuration = G726Configuration.ReadStream(stream, out string? reason)
                ?? throw new NotSupportedException(reason);
            return new G726Decoder(stream.StreamIndex, configuration, allocator);
        }

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            G726Configuration? configuration = G726Configuration.ReadStream(stream, out _);
            return configuration is null ? null : new AudioStreamMetadata(G726Configuration.SampleRate, 1,
                channelOrder: ["mono"]);
        }
    }
}
