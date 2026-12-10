// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1
{
    /// <summary>Encodes independently coded AV1 Main pictures at a fixed quantizer index.</summary>
    public class Av1EncoderFactory(int quantizerIndex = 96) : IVideoEncoderFactory
    {
        public string ImplementationId => "mediana.av1.encoder";
        public string CodecId => Av1CodecConfigurationRecord.CodecId;

        /// <summary>Creates an encoder for eight-bit progressive grayscale or planar 4:2:0 input.</summary>
        public IMediaEncoder<VideoFrame> Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0) =>
            new Av1IntraEncoder(format, timeBase, allocator, quantizerIndex, streamIndex, temporalDelimiter: false);
    }
}
