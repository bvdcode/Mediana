// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Ffv1
{
    /// <summary>Encodes progressive 8-bit planar YUV as independent lossless FFV1 version 3 pictures with slice CRCs.</summary>
    public class Ffv1EncoderFactory : IVideoEncoderFactory
    {
        public string ImplementationId => "mediana.ffv1.encoder";
        public string CodecId => Ffv1StreamConfiguration.CodecId;

        public IMediaEncoder<VideoFrame> Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
            => new Ffv1Encoder(format, timeBase, allocator, streamIndex);
    }
}
