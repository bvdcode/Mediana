// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    /// <summary>Decodes VC-3 DNxHD and DNxHR pictures in managed code.</summary>
    public class Vc3DecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.vc3";
        public string CodecId => Vc3CodingUnitHeader.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream does not contain VC-3 video.";
            }
            if (!stream.Configuration.IsEmpty)
            {
                return "VC-3 configuration must be carried by the coded pictures.";
            }
            return stream.Format == StreamFormats.Vc3WithAvidAlpha ? null : StreamFormats.Vc3.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            Require(stream);
            Vc3PictureDecoder decoder = new(stream, allocator);
            return new IntraPictureVideoDecoder(stream.StreamIndex, decoder.Decode);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            Require(stream);
            return new Vc3RandomAccessInspector(stream.StreamIndex);
        }

        private void Require(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
        }
    }
}
