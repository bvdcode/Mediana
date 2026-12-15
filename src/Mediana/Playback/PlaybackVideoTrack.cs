// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana
{
    internal class PlaybackVideoTrack(EncodedStreamInfo stream, MediaTimeRange? range,
        DecodedFrameReader<VideoFrame> pipeline) : PlaybackTrack<VideoFrame>(stream, range, pipeline)
    {
        public async ValueTask PrepareSelectionAsync(TimeSpan time, MediaTimestamp origin,
            PlaybackFrameSelection selection, CancellationToken token)
        {
            TimeSpan? firstStart = selection switch
            {
                PlaybackFrameSelection.AtOrAfter => time,
                PlaybackFrameSelection.PreviousRandomAccess => null,
                _ => throw new ArgumentOutOfRangeException(nameof(selection))
            };
            MediaTimestamp target = PlaybackClock.RestartBoundary(time, Stream.TimeBase);
            await RestartAsync(target, origin, token, keepPreroll: firstStart is null).ConfigureAwait(false);
            await PrepareAsync(firstStart, token).ConfigureAwait(false);
        }

        protected override (MediaTimestamp Start, MediaDuration Duration) Timing(VideoFrame frame) =>
            (frame.Timestamp ?? throw new NotSupportedException("Video playback requires timestamps."),
                frame.Duration ?? throw new NotSupportedException("Video playback requires display durations."));

        protected override VideoFrame Clip(VideoFrame frame, MediaTimestamp start, MediaTimestamp end, CancellationToken token)
        {
            MediaTimestamp first = start.ReduceClock();
            MediaTimestamp after = end.AlignToTickRate(first.TimeBase.Denominator);
            MediaTimeRange interval = new(first, after);
            return frame.WithTiming(first, interval.Duration);
        }
    }
}
