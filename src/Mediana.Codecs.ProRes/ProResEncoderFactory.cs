// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.ProRes
{
    /// <summary>Encodes progressive, limited-range 10-bit 4:2:2 pictures as ProRes 422 Standard.</summary>
    /// <param name="quantizationIndex">Slice quantization index from 1 through 224.</param>
    public class ProResEncoderFactory(int quantizationIndex = 8) : IVideoEncoderFactory
    {
        public string ImplementationId => "mediana.prores.encoder";
        public string CodecId => ProResFrameHeader.CodecId;

        public IMediaEncoder<VideoFrame> Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
            => new ProResEncoder(format, timeBase, allocator, streamIndex, quantizationIndex);
    }
}
