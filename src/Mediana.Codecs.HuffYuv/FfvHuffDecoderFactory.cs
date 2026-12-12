// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    /// <summary>Managed decoder for interleaved and planar FFVHUFF lossless video.</summary>
    public class FfvHuffDecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.ffvhuff";
        public string CodecId => FfvHuffConfiguration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream does not contain FFVHUFF video.";
            }
            return StreamFormats.FfvHuff.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            Validate(stream);
            if (FfvHuffConfiguration.UsesPlanarConfiguration(stream.Configuration.Span))
            {
                FfvHuffPictureDecoder pictures = new(stream, FfvHuffConfiguration.Read(stream.Configuration), allocator);
                return new IntraPictureVideoDecoder(stream.StreamIndex, pictures.Decode);
            }
            HuffYuvPictureDecoder interleaved = new(stream, HuffYuvConfiguration.Read(stream.Configuration), allocator);
            return new IntraPictureVideoDecoder(stream.StreamIndex, interleaved.Decode);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            Validate(stream);
            return new HuffYuvRandomAccessInspector(stream.StreamIndex);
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
