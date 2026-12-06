// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Processing;

namespace Mediana
{
    /// <summary>Owns one position in an indexed input. Calls are serialized by the owning session.</summary>
    internal class IndexedVideoIntervals : IDisposable
    {
        private IndexedVideoContinuation? current;

        public IndexedVideoContinuation? Begin(MediaEngine engine, IReadOnlyList<MediaTrackRequest> tracks,
            MediaBufferAllocator inputAllocator, MediaProcessingOptions options)
        {
            VideoEncodingRequest? video = null;
            foreach (MediaTrackRequest track in tracks)
            {
                if (track is VideoEncodingRequest candidate)
                {
                    if (video is not null) { Clear(); return null; }
                    video = candidate;
                }
            }
            if (!options.ReuseVideoDecoder || options.Selection is not MediaTimeRange range ||
                video is not { IntervalAlignment: VideoIntervalAlignment.CompleteFrames, IndexedGroups: null })
            {
                Clear();
                return null;
            }
            if (current?.CanResume(engine, video, options.Input, range.Start) == true)
            {
                current.Budget.Reset();
            }
            else
            {
                Clear();
                current = new(engine, video.InputStreamIndex, options.Input,
                    inputAllocator.CreateScope(options.Input.BufferBudgetBytes), video.BufferPreparedFrames);
            }
            current.IntervalEnd = range.End;
            return current;
        }

        public void Finish(bool completed)
        {
            if (!completed || current?.HasBoundary != true) { Clear(); }
        }

        public void Clear()
        {
            IndexedVideoContinuation? previous = current;
            current = null;
            previous?.Dispose();
        }

        public void Dispose()
        {
            Clear();
            GC.SuppressFinalize(this);
        }
    }
}
