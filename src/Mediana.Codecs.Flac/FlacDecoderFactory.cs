// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Core.Audio;
using Mediana.Core.Memory;

using Mediana.Formats.Audio;

namespace Mediana.Codecs.Flac
{
    /// <summary>Decodes FLAC from contiguous encoded chunks starting at frame zero or from independent frame packets.
    /// Outputs native-endian interleaved signed32 PCM with the original precision left-aligned.
    /// Checks frame/header CRC and sequential sample counts; STREAMINFO MD5 verification is not performed.</summary>
    public class FlacDecoderFactory : IAudioDecoderFactory, IRandomAccessDecoderFactory
    {
        private readonly int maxFrameBytes;

        public FlacDecoderFactory(int maxFrameBytes = int.MaxValue / 8)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxFrameBytes, 16);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(maxFrameBytes, int.MaxValue / 8);
            this.maxFrameBytes = maxFrameBytes;
        }

        public string ImplementationId => "mediana.flac";
        public string CodecId => FlacConfiguration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                return "The stream is not FLAC audio.";
            }
            string? formatReason = StreamFormats.FlacFrame == stream.Format ? null : StreamFormats.Flac.GetUnsupportedReason(stream.Format);
            if (formatReason is not null)
            {
                return formatReason;
            }
            FlacConfiguration configuration = FlacConfiguration.ReadStreamInfo(stream.Configuration.Span);
            return configuration.MinimumFrameBytes > maxFrameBytes ? "The FLAC frames exceed the configured byte limit." : null;
        }

        /// <summary>Calls must not overlap. Failure/cancellation requires reset or disposal.
        /// After reset, a complete frame packet establishes its coded sample position.
        /// Native FLAC byte chunks restart at frame zero. Custom channel masks require container-level handling.</summary>
        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            string? reason = GetUnsupportedReason(stream);
            if (reason is not null)
            {
                throw new NotSupportedException(reason);
            }
            FlacConfiguration configuration = FlacConfiguration.ReadStreamInfo(stream.Configuration.Span);
            return new FlacDecoder(stream.StreamIndex, configuration, allocator, maxFrameBytes, stream.Format == StreamFormats.FlacFrame);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            return new FlacRandomAccessInspector(stream.StreamIndex,
                FlacConfiguration.ReadStreamInfo(stream.Configuration.Span), stream.Format == StreamFormats.FlacFrame);
        }
    }
}
