// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Mpeg2
{
    /// <summary>Decodes MPEG-1 Video I, P and B pictures from elementary stream fragments or complete pictures.</summary>
    public class Mpeg1DecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        /// <summary>Deliver completed pictures immediately for a stream known to contain no B pictures.
        /// A B picture in this mode is a decoding error.</summary>
        public bool AssumeNoBFrames { get; init; }

        public string ImplementationId => "mediana.mpeg1video";
        public string CodecId => "mpeg1video";

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream is not MPEG-1 video.";
            }
            return stream.Format == StreamFormats.Mpeg1Picture ? null : StreamFormats.Mpeg1Video.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            Mpeg2VideoDecoder decoder = new(stream, allocator, mpeg1: true, assumeNoBFrames: AssumeNoBFrames);
            return stream.Format.Boundary == EncodedPacketBoundary.AccessUnit ? decoder
                : new StartCodeVideoDecoder(new(stream.StreamIndex, allocator, Mpeg2StartCodes.Classify), decoder);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason) { throw new NotSupportedException(reason); }
            return new MpegVideoRestartInspector(stream.StreamIndex, mpeg1: true);
        }
    }
}
