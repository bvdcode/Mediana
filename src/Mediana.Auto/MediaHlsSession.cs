// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Streaming.Hls;

namespace Mediana
{
    /// <summary>Owns the VOD index and read cache. Serialize operations and disposal on a single session.</summary>
    public class MediaHlsSession : IAsyncDisposable
    {
        private readonly Stream input;
        private readonly MediaInput file;
        private readonly IAsyncDisposable index;
        private readonly HlsVodSchedule plan;
        private bool disposed;

        internal MediaHlsSession(Stream input, MediaInput file, IAsyncDisposable index, HlsVodSchedule plan)
        {
            this.input = input;
            this.file = file;
            this.index = index;
            this.plan = plan;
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

        public string CreateMediaPlaylist(Func<int, string>? segmentUri = null) =>
            Plan.CreateMediaPlaylist(segmentUri ?? (number => FormattableString.Invariant($"{number}.ts")));

        public ValueTask<string> CreateMasterPlaylistAsync(string playlistUri = "index.m3u8",
            CancellationToken cancellationToken = default) => Plan.CreateMasterPlaylistAsync(playlistUri, cancellationToken);

        public ValueTask<HlsMediaSegment> WriteSegmentAsync(int number, Stream destination,
            CancellationToken cancellationToken = default)
        {
            MediaInput.ValidateDestination(input, destination);
            return Plan.WriteSegmentAsync(number, destination, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            try
            {
                await index.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await file.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
