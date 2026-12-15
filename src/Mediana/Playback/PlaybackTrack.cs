// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana
{
    internal abstract class PlaybackTrack<TFrame>(EncodedStreamInfo stream, MediaTimeRange? range,
        DecodedFrameReader<TFrame> pipeline) : IDisposable where TFrame : class, IDisposable
    {
        private MediaTimestamp? minimum = range?.Start;
        private MediaTimestamp? previous;
        private TFrame? pending;
        private bool ended;
        private bool disposed;

        public EncodedStreamInfo Stream { get; } = stream;
        public bool CanSeek => pipeline.CanSeek;
        public MediaTimestamp? Start { get; private set; } = range?.Start;
        public MediaTimestamp? End { get; private set; } = range?.End;
        public bool EndKnown => range.HasValue || ended;
        internal TFrame? Pending => pending;
        public TimeSpan? Next { get; private set; }

        protected abstract (MediaTimestamp Start, MediaDuration Duration) Timing(TFrame frame);
        protected abstract TFrame? Clip(TFrame frame, MediaTimestamp start, MediaTimestamp end, CancellationToken token);

        public async ValueTask PrepareAsync(CancellationToken token)
        {
            while (pending is null && !ended)
            {
                token.ThrowIfCancellationRequested();
                TFrame? frame = await pipeline.ReadAsync(token).ConfigureAwait(false);
                if (frame is null)
                {
                    ended = true;
                    break;
                }
                try
                {
                    (MediaTimestamp start, MediaDuration duration) = Timing(frame);
                    if (duration.Value == 0 || previous is MediaTimestamp last && start.CompareTo(last) < 0)
                    {
                        throw new InvalidDataException("Playback requires ordered timestamps and positive frame durations.");
                    }
                    previous = start;
                    if (range is MediaTimeRange limit && start.CompareTo(limit.End) >= 0)
                    {
                        ended = true;
                        break;
                    }
                    MediaTimestamp end = PlaybackClock.Add(start, duration);
                    if (range is null && (End is null || end.CompareTo(End.Value) > 0))
                    {
                        End = end;
                    }
                    if (minimum is MediaTimestamp lower && end.CompareTo(lower) <= 0)
                    {
                        continue;
                    }
                    MediaTimestamp first = minimum is MediaTimestamp from && start.CompareTo(from) < 0 ? from : start;
                    MediaTimestamp after = range is MediaTimeRange until && end.CompareTo(until.End) > 0 ? until.End : end;
                    if (first.CompareTo(after) >= 0)
                    {
                        continue;
                    }
                    if (start == first && end == after)
                    {
                        pending = frame;
                        frame = null;
                    }
                    else
                    {
                        pending = Clip(frame, first, after, token);
                        if (pending is null)
                        {
                            continue;
                        }
                        first = Timing(pending).Start;
                    }
                    Start ??= first;
                    Next = PlaybackClock.At(first);
                }
                finally
                {
                    frame?.Dispose();
                }
            }
        }

        public TFrame Take()
        {
            TFrame result = pending ?? throw new InvalidOperationException("No playback frame is ready.");
            pending = null;
            Next = null;
            return result;
        }

        public void Finish()
        {
            ended = true;
            pending?.Dispose();
            pending = null;
            previous = null;
            Next = null;
        }

        public async ValueTask SeekAsync(MediaTimestamp target, CancellationToken token)
        {
            Finish();
            minimum = range is MediaTimeRange declared && declared.Start.CompareTo(target) > 0 ? declared.Start : target;
            ended = range is MediaTimeRange limit && minimum.Value.CompareTo(limit.End) >= 0;
            if (!ended)
            {
                await pipeline.SeekAsync(minimum.Value, token).ConfigureAwait(false);
                if (Stream.Kind == MediaKind.Video)
                {
                    pipeline.DiscardVideoPrerollBefore(minimum.Value);
                }
            }
        }

        public void Dispose()
        {
            if (!disposed)
            {
                disposed = true;
                try { pending?.Dispose(); }
                finally { pipeline.Dispose(); }
            }
            GC.SuppressFinalize(this);
        }
    }
}
