// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.H264;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    internal static class HlsVideoPreparation
    {
        internal static (HlsVideoWindow[] Windows, EncodedStreamInfo Output, HlsVodOptions Options) Prepare(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            EncodedStreamInfo video, Mp4AvcSegment[]? copies, string? videoReason, HlsCueSelection? cue,
            MediaEngineBuilder engine, CancellationToken cancellationToken)
        {
            if (copies is not null)
            {
                return PrepareCopied(video, copies, cue, options);
            }

            return PrepareEncoded(reader, allocator, options, video, videoReason, engine, cancellationToken);
        }

        private static (HlsVideoWindow[] Windows, EncodedStreamInfo Output, HlsVodOptions Options) PrepareCopied(
            EncodedStreamInfo video, Mp4AvcSegment[] copies, HlsCueSelection? cue, HlsVodOptions options)
        {
            HlsVideoWindow[] windows = cue is null
                ? copies.Select(item => new HlsVideoWindow(item.Number, item.PresentationStart, item.Duration)).ToArray()
                : [cue.Window];
            return (windows, video, options);
        }

        private static (HlsVideoWindow[] Windows, EncodedStreamInfo Output, HlsVodOptions Options) PrepareEncoded(
            IIndexedPacketTimingReader reader, MediaBufferAllocator allocator, HlsVodOptions options,
            EncodedStreamInfo video, string? videoReason, MediaEngineBuilder engine, CancellationToken cancellationToken)
        {
            HlsAvcEncoding settings = options.VideoEncoding ?? throw new NotSupportedException(
                $"Supply video encoding settings. {videoReason}");
            if (settings.Decoder.GetUnsupportedReason(video) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            if (settings.Decoder is not IRandomAccessDecoderFactory)
            {
                throw new NotSupportedException("On-demand video encoding requires decoder restart inspection.");
            }
            engine.AddVideoDecoder(settings.Decoder);
            using VideoSegmentPlan intervals = VideoSegmentPlanner.Create(reader, video.StreamIndex,
                options.Planning.TargetDuration, options.MaximumSegmentDuration, allocator, cancellationToken);
            if (intervals.Count > options.Planning.MaximumSegments)
            {
                throw new NotSupportedException("The video segment count exceeds the configured limit.");
            }

            HlsVideoWindow[] windows = intervals
                .Select((range, number) => new HlsVideoWindow(number, range.Start, range.Duration)).ToArray();
            VideoDisplayMatrix matrix = video.DisplayMatrix ??
                throw new NotSupportedException("Video encoding requires a declared display transform.");
            if (options.BrowserCompatible)
            {
                settings = HlsBrowserProfile.Fit(settings, matrix, intervals.PeakFrameRate, allocator);
                options = options with { VideoEncoding = settings };
            }
            using VideoPreparation prepared = new(settings.InputFormat, matrix, allocator, settings.Preparation);
            using H264Encoder encoder = H264Encoder.Create(prepared.OutputFormat, windows[0].Start.TimeBase, allocator, settings.Encoder);
            EncodedStreamInfo output = encoder.Stream;
            return (windows, output, options);
        }
    }
}
