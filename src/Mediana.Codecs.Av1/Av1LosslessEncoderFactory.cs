// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1
{
    /// <summary>Encodes progressive eight-bit AV1 Main pictures with lossless, independently coded frames.</summary>
    public class Av1LosslessEncoderFactory : IVideoEncoderFactory
    {
        public string ImplementationId => "mediana.av1.lossless";
        public string CodecId => Av1CodecConfigurationRecord.CodecId;

        public IMediaEncoder<VideoFrame> Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0) =>
            new Av1Encoder(format, timeBase, allocator, 0, streamIndex, temporalDelimiter: true, keyFrameInterval: 1);
    }
}
