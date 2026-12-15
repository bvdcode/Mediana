// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    /// <summary>Decoder and opening format used to declare an AVC rendition before the first segment is requested.</summary>
    public record HlsAvcEncoding(IVideoDecoderFactory Decoder, VideoFormat InputFormat)
    {
        public H264EncoderOptions Encoder { get; init; } = new();
        public VideoPreparationOptions Preparation { get; init; } = new();
    }
}
