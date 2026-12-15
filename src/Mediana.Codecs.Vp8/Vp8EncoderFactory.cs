// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.Vp8
{
    /// <summary>Encodes progressive I420 pictures at a fixed VP8 quantizer index (0–127).
    /// The key frame interval counts pictures, including the opening key frame.</summary>
    public class Vp8EncoderFactory(int quantizerIndex = 32, int keyFrameInterval = 30) : IVideoEncoderFactory
    {
        public string ImplementationId => "mediana.vp8.encoder";
        public string CodecId => "vp8";

        public Vp8Encoder Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0) =>
            new(format, timeBase, allocator, streamIndex, quantizerIndex, keyFrameInterval);

        IMediaEncoder<VideoFrame> IEncoderFactory<VideoFrame, VideoFormat>.Create(VideoFormat format, TimeBase timeBase,
            MediaBufferAllocator allocator, int streamIndex) => Create(format, timeBase, allocator, streamIndex);
    }
}
