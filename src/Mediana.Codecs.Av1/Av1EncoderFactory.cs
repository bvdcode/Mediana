// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1
{
    /// <summary>Encodes AV1 Main at a fixed quantizer index and key-picture interval in frames.</summary>
    public class Av1EncoderFactory(int quantizerIndex, int keyFrameInterval) : IVideoEncoderFactory
    {
        /// <summary>Encodes every picture independently at the specified quantizer index.</summary>
        public Av1EncoderFactory(int quantizerIndex = 96) : this(quantizerIndex, keyFrameInterval: 1)
        {
        }

        public string ImplementationId => "mediana.av1.encoder";
        public string CodecId => Av1CodecConfigurationRecord.CodecId;

        /// <summary>Creates an encoder for eight-bit progressive grayscale or planar 4:2:0 input.</summary>
        public IMediaEncoder<VideoFrame> Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0) =>
            new Av1Encoder(format, timeBase, allocator, quantizerIndex, streamIndex, temporalDelimiter: false, keyFrameInterval);
    }
}
