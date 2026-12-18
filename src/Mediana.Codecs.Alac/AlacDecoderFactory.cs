// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Alac
{
    /// <summary>Decodes independent ALAC access units to interleaved, left-aligned signed32 PCM.</summary>
    public class AlacDecoderFactory : IAudioDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.alac";
        public string CodecId => AlacConfiguration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            _ = ReadConfiguration(stream, out string? reason);
            return reason;
        }

        private (AlacConfiguration Configuration, string[] Channels)? ReadConfiguration(EncodedStreamInfo stream, out string? reason)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                reason = "The stream is not ALAC audio.";
                return null;
            }
            reason = StreamFormats.Alac.GetUnsupportedReason(stream.Format);
            if (reason is not null)
            {
                return null;
            }
            AlacConfiguration? configuration = AlacConfiguration.Read(stream.Configuration.Span, out reason);
            if (configuration is null) { return null; }
            string[]? channels = configuration.GetChannelOrder(out reason);
            return channels is null ? null : (configuration, channels);
        }

        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            (AlacConfiguration configuration, string[] channels) = ReadConfiguration(stream, out string? reason)
                ?? throw new NotSupportedException(reason);
            return new AlacDecoder(stream.StreamIndex, configuration, channels, allocator);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            return new AlacRandomAccessInspector(stream.StreamIndex);
        }
    }
}
