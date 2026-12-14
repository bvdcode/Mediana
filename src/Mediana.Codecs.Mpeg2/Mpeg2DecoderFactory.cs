// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Mpeg2
{
    /// <summary>Decodes MPEG-2 frame pictures and complementary field pictures in Simple, Main and 4:2:2 profiles.</summary>
    public class Mpeg2DecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.mpeg2video";
        public string CodecId => "mpeg2video";

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream is not MPEG-2 video.";
            }
            return stream.Format == StreamFormats.Mpeg2Picture ? null : StreamFormats.Mpeg2Video.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            Mpeg2VideoDecoder decoder = new(stream, allocator);
            return stream.Format.Boundary == EncodedPacketBoundary.AccessUnit ? decoder
                : new StartCodeVideoDecoder(new(stream.StreamIndex, allocator, Mpeg2StartCodes.Classify), decoder);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason) { throw new NotSupportedException(reason); }
            return new MpegVideoRestartInspector(stream.StreamIndex, mpeg1: false);
        }
    }
}
