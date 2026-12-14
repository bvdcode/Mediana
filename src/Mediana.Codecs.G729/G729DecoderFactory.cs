// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G729
{
    /// <summary>Decodes G.729 and Annex A speech payloads and G.192 word-serial frames.</summary>
    public class G729DecoderFactory : IAudioDecoderFactory, IStreamMetadataReader
    {
        public string ImplementationId => "mediana.g729";
        public string CodecId => G729Speech.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                return "The stream is not G.729 speech.";
            }
            if (!stream.Configuration.IsEmpty)
            {
                return "An 8 kbps G.729 stream must have no codec configuration bytes.";
            }
            return stream.Format == StreamFormats.G729Serial ? null : StreamFormats.G729Speech.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            return new G729AudioDecoder(stream.StreamIndex, stream.Format == StreamFormats.G729Serial, allocator);
        }

        public StreamMetadata? Read(EncodedStreamInfo stream) => GetUnsupportedReason(stream) is null
            ? new AudioStreamMetadata(G729Speech.SampleRate, 1, channelOrder: ["mono"]) : null;
    }
}
