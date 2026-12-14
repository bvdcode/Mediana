// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.UtVideo
{
    /// <summary>Managed decoder for classic eight-bit, Huffman-coded Ut Video.</summary>
    public class UtVideoDecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.utvideo";
        public string CodecId => UtVideoConfiguration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream does not contain Ut Video.";
            }
            return StreamFormats.UtVideo.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            UtVideoConfiguration configuration = ReadConfiguration(stream);
            UtVideoPictureDecoder pictures = new(stream, configuration, allocator);
            return new IntraPictureVideoDecoder(stream.StreamIndex, pictures.Decode);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            UtVideoConfiguration configuration = ReadConfiguration(stream);
            int minimum = UtVideoFrameLayout.MinimumPacketBytes(configuration.PixelFormat.Planes.Count, configuration.Bands);
            return new UtVideoRandomAccessInspector(stream.StreamIndex, minimum);
        }

        private UtVideoConfiguration ReadConfiguration(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            return UtVideoConfiguration.Read(stream.Configuration.Span);
        }
    }
}
