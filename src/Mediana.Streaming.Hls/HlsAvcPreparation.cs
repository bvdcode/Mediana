// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    /// <summary>Resolve the decoder and opening picture only when video encoding or geometry checks require it.</summary>
    public record HlsAvcPreparation(MediaEngine Engine)
    {
        public H264EncoderOptions Encoder { get; init; } = new();
        public VideoPreparationOptions Preparation { get; init; } = new();

        internal async ValueTask<HlsVodOptions> PrepareAsync(IIndexedPacketTimingReader reader,
            EncodedStreamInfo video, MediaBufferAllocator allocator, HlsVodOptions options, CancellationToken token)
        {
            VideoFormat format = video.VideoFormat ??
                await Engine.ReadOpeningFormatAsync(reader, video, allocator, options.Input, token).ConfigureAwait(false);
            return options with
            {
                AvcPreparation = null,
                VideoEncoding = new(Engine.GetVideoDecoderFactory(video), format)
                {
                    Encoder = Encoder,
                    Preparation = Preparation
                }
            };
        }
    }
}
