// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Streaming.Hls;

namespace Mediana
{
    /// <summary>Owns the VOD index and read cache. Serialize operations and disposal on a single session.</summary>
    public class MediaHlsSession : IAsyncDisposable
    {
        private readonly MediaInput file;
        private readonly IAsyncDisposable index;
        private readonly HlsVodSchedule plan;
        private MeasuredHlsSegment? measured;
        private bool disposed;
        private int busy;

        internal MediaHlsSession(MediaInput file, IAsyncDisposable index, HlsVodSchedule plan, MediaTracks tracks)
        {
            this.file = file;
            this.index = index;
            this.plan = plan;
            VideoStream = tracks.Video ?? throw new ArgumentException("HLS requires a video stream.", nameof(tracks));
            AudioStream = tracks.Audio;
        }

        public HlsVodSchedule Plan
        {
            get
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return plan;
            }
        }

        public int SegmentCount => Plan.SegmentCount;
        /// <summary>Selected source video track, before any transcoding.</summary>
        public EncodedStreamInfo VideoStream { get; }
        /// <summary>Selected source audio track, or null for video-only output.</summary>
        public EncodedStreamInfo? AudioStream { get; }
        public long BufferBudgetBytes => file.Allocator.LimitBytes;
        /// <summary>Live allocator charges including retained decoder buffers, read cache and any captured segment.</summary>
        public long AllocatedBufferBytes => file.Allocator.AllocatedBytes;
        public long CachedSegmentBytes => measured?.Length ?? 0;
        public bool HasInput => file.Binding.Input is not null;

        /// <summary>Release a borrowed seekable stream. The caller owns and closes it.</summary>
        public async ValueTask DetachInputAsync()
        {
            Enter();
            try { await file.Binding.DetachAsync().ConfigureAwait(false); }
            finally { Exit(); }
        }

        /// <summary>Borrow a seekable replacement positioned at the same immutable file content.
        /// Length is checked. The caller guarantees byte identity.</summary>
        public void AttachInput(Stream stream)
        {
            Enter();
            try { file.Binding.Attach(stream); }
            finally { Exit(); }
        }

        public string CreateMediaPlaylist(Func<int, string>? segmentUri = null) =>
            Plan.CreateMediaPlaylist(segmentUri ?? (number => FormattableString.Invariant($"{number}.ts")));

        public async ValueTask<string> CreateMasterPlaylistAsync(string playlistUri = "index.m3u8",
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return await plan.CreateMasterPlaylistAsync(playlistUri, MeasureAsync, cancellationToken).ConfigureAwait(false);
            }
            finally { Exit(); }
        }

        private async ValueTask MeasureAsync(CancellationToken token)
        {
            RequireInput();
            measured = await MeasuredHlsSegment.CaptureAsync(plan, file.Allocator, token).ConfigureAwait(false);
        }

        public async ValueTask<HlsMediaSegment> WriteSegmentAsync(int number, Stream destination,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                MediaInput.ValidateDestination(file.Binding.Input, destination);
                cancellationToken.ThrowIfCancellationRequested();
                if (measured is not null && number == measured.Segment.Number)
                {
                    return await measured.ReplayAsync(destination, cancellationToken).ConfigureAwait(false);
                }
                RequireInput();
                return await plan.WriteSegmentAsync(number, destination, cancellationToken).ConfigureAwait(false);
            }
            finally { Exit(); }
        }

        private void RequireInput()
        {
            if (!HasInput) { throw new InvalidOperationException("Attach the input stream before reading."); }
        }

        private void Enter()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Operations on an HLS session must not overlap.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);

        public async ValueTask DisposeAsync()
        {
            if (disposed) { return; }
            Enter();
            disposed = true;
            try
            {
                MeasuredHlsSegment? sample = measured;
                measured = null;
                if (sample is not null) { await sample.DisposeAsync().ConfigureAwait(false); }
            }
            finally
            {
                try { await index.DisposeAsync().ConfigureAwait(false); }
                finally { await file.DisposeAsync().ConfigureAwait(false); }
            }
        }
    }
}
