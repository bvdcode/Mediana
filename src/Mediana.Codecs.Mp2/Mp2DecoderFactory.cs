// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Mp2
{
    /// <summary>Decodes MPEG-1 and MPEG-2 Layer II to interleaved float32 PCM.
    /// Accepts complete frames or consecutive byte fragments with a four-byte opening header as configuration.</summary>
    public class Mp2DecoderFactory : IAudioDecoderFactory
    {
        public string ImplementationId => "mediana.mp2";
        public string CodecId => Mp2FrameHeader.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                return "The stream is not MPEG Layer II audio.";
            }
            if (stream.Format != StreamFormats.Mp2 && stream.Format != StreamFormats.Mp2ByteStream)
            {
                return StreamFormats.Mp2.GetUnsupportedReason(stream.Format);
            }
            if (stream.Configuration.Length != Mp2FrameHeader.HeaderBytes ||
                !Mp2FrameHeader.TryRead(stream.Configuration.Span, out Mp2FrameHeader header))
            {
                return "The transport must supply an indexed-bitrate Layer II opening header.";
            }
            return header.Emphasis != 0 ? "MPEG Layer II de-emphasis is not supported." : null;
        }

        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            return new Mp2Decoder(stream, Mp2FrameHeader.Read(stream.Configuration.Span), allocator);
        }
    }
}
