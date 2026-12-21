// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    internal class IndexedVideoContinuation(MediaEngine engine, int streamIndex, MediaOpenOptions options,
        MediaBufferAllocator allocator, bool buffered) : IDisposable
    {
        private VideoFrame? boundary;

        public MediaBufferAllocator Allocator { get; } = allocator;
        public MediaReadBudget Budget { get; } = new(options.MaxPacketReads, options.MaxFrameReads);
        public MediaDecodePipeline<VideoFrame>? Decoder { get; set; }
        public SemaphoreSlim? ReadGate { get; } = buffered ? new(1, 1) : null;
        public MediaTimestamp IntervalEnd { get; set; }
        public bool HasBoundary => boundary is not null;

        public bool TryResume(MediaEngine nextEngine, VideoEncodingRequest request, MediaOpenOptions nextOptions, MediaTimestamp start)
        {
            if (nextEngine != engine || request.InputStreamIndex != streamIndex || request.BufferPreparedFrames != buffered ||
                nextOptions != options || boundary?.Timestamp is not MediaTimestamp time || time.CompareTo(start) > 0)
            {
                return false;
            }
            if (time != start)
            {
                TakeBoundary()?.Dispose();
            }
            Budget.Reset();
            return true;
        }

        public void RetainBoundary(VideoFrame frame)
        {
            if (frame.Timestamp == IntervalEnd) { boundary = frame.Retain(); }
        }

        public VideoFrame? TakeBoundary()
        {
            VideoFrame? frame = boundary;
            boundary = null;
            return frame;
        }

        public void Dispose()
        {
            try { TakeBoundary()?.Dispose(); }
            finally
            {
                try { Decoder?.Dispose(); }
                finally { ReadGate?.Dispose(); }
            }
            GC.SuppressFinalize(this);
        }
    }
}
