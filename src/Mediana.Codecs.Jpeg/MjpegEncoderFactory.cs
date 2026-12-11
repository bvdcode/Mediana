// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    /// <summary>Encodes progressive Motion JPEG with a complete, independently decodable JPEG in each packet.</summary>
    public class MjpegEncoderFactory(JpegEncodingOptions? options = null) : IVideoEncoderFactory
    {
        private readonly JpegEncodingOptions settings = options ?? new();

        public string ImplementationId => "mediana.mjpeg.encoder";
        public string CodecId => "mjpeg";

        public IMediaEncoder<VideoFrame> Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator,
            int streamIndex = 0) => new MjpegEncoder(format, timeBase, streamIndex, settings, allocator);
    }
}
