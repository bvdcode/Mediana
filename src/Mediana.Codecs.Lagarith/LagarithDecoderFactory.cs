// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Lagarith
{
    /// <summary>Managed decoder for eight-bit Lagarith RGB, RGBA, YUY2 and YV12 pictures.</summary>
    public class LagarithDecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.lagarith";
        public string CodecId => LagarithConfiguration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream does not contain Lagarith video.";
            }
            return StreamFormats.Lagarith.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            Validate(stream);
            LagarithPictureDecoder pictures = new(stream, LagarithConfiguration.Read(stream.Configuration.Span), allocator);
            return new IntraPictureVideoDecoder(stream.StreamIndex, pictures.Decode);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            Validate(stream);
            return new LagarithRandomAccessInspector(stream.StreamIndex);
        }

        private void Validate(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
        }
    }
}
