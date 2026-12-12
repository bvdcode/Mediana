// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    /// <summary>Managed decoder for classic 8-bit HuffYUV YUV 4:2:2, RGB24 and RGBA32 pictures.</summary>
    public class HuffYuvDecoderFactory : IVideoDecoderFactory, IRandomAccessDecoderFactory
    {
        public string ImplementationId => "mediana.huffyuv";
        public string CodecId => HuffYuvConfiguration.CodecId;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                return "The stream does not contain HuffYUV video.";
            }
            return StreamFormats.HuffYuv.GetUnsupportedReason(stream.Format);
        }

        public IMediaCodec<MediaPacket, VideoFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            Validate(stream);
            HuffYuvPictureDecoder pictures = new(stream, HuffYuvConfiguration.Read(stream.Configuration), allocator);
            return new IntraPictureVideoDecoder(stream.StreamIndex, pictures.Decode);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            Validate(stream);
            return new HuffYuvRandomAccessInspector(stream.StreamIndex);
        }

        private void Validate(EncodedStreamInfo stream)
        {
            if (GetUnsupportedReason(stream) is string reason) { throw new NotSupportedException(reason); }
        }
    }
}
