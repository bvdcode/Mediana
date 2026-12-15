// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    internal class AlignedVideoReader(MediaDecodePipeline<VideoFrame> pipeline, MediaReadBudget? budget, MediaTimeRange range)
        : DecodedFrameReader<VideoFrame>(pipeline, budget)
    {
        private MediaDuration? shift;
        private bool opening = true;
        private bool ended = range.Start == range.End;

        public override async ValueTask<VideoFrame?> ReadAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (opening && !ended)
            {
                opening = false;
                if (CanSeek)
                {
                    await RestartAsync(range.Start, token).ConfigureAwait(false);
                }
            }
            while (!ended)
            {
                VideoFrame? frame = await base.ReadAsync(token).ConfigureAwait(false);
                if (frame is null)
                {
                    ended = true;
                    break;
                }
                try
                {
                    MediaTimestamp time = frame.Timestamp
                        ?? throw new NotSupportedException("Frame-aligned presentation requires video timestamps.");
                    if (time.CompareTo(range.Start) < 0)
                    {
                        continue;
                    }
                    if (time.CompareTo(range.End) >= 0)
                    {
                        ended = true;
                        break;
                    }

                    shift ??= GetShift(time);
                    MediaTimestamp start = PlaybackClock.Subtract(time, shift.Value);
                    MediaDuration? duration = frame.Duration;
                    if (duration is MediaDuration length && PlaybackClock.Add(start, length).CompareTo(range.End) > 0)
                    {
                        duration = new MediaTimeRange(start.ReduceClock(), range.End.ReduceClock()).Duration;
                    }
                    if (start == time && duration == frame.Duration)
                    {
                        VideoFrame result = frame;
                        frame = null;
                        return result;
                    }
                    return frame.WithTiming(start, duration);
                }
                finally
                {
                    frame?.Dispose();
                }
            }
            return null;
        }

        public override async ValueTask SeekAsync(MediaTimestamp target, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!CanSeek)
            {
                throw new NotSupportedException("The selected video decoder cannot seek.");
            }
            ended = target.CompareTo(range.End) >= 0 || range.Start == range.End;
            if (ended)
            {
                return;
            }
            if (target.CompareTo(range.Start) <= 0)
            {
                await RestartAsync(range.Start, token).ConfigureAwait(false);
                return;
            }
            if (shift is null && Pipeline.FindIndexedFrameTime(range.Start, token) is MediaTimestamp time)
            {
                if (time.CompareTo(range.End) >= 0)
                {
                    ended = true;
                    return;
                }
                shift = GetShift(time);
            }
            if (shift is null)
            {
                using VideoFrame? first = await ReadAsync(token).ConfigureAwait(false);
                if (first is null || shift is null)
                {
                    return;
                }
            }
            await RestartAsync(PlaybackClock.Add(target, shift.Value), token).ConfigureAwait(false);
        }

        private MediaDuration GetShift(MediaTimestamp first) =>
            new MediaTimeRange(range.Start.ReduceClock(), first.ReduceClock()).Duration;

        protected override MediaTimestamp? GetPrerollBoundary(MediaTimestamp start)
        {
            if (ended || shift is not MediaDuration offset ||
                start.CompareTo(range.Start) <= 0 || start.CompareTo(range.End) >= 0)
            {
                return null;
            }
            return PlaybackClock.Add(start, offset);
        }

        private async ValueTask RestartAsync(MediaTimestamp target, CancellationToken token)
        {
            await base.SeekAsync(target, token).ConfigureAwait(false);
            Pipeline.SetVideoPresentationStart(range.Start);
            opening = false;
        }
    }
}
