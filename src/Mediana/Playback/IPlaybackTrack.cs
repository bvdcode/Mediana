// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana
{
    internal interface IPlaybackTrack : IDisposable
    {
        EncodedStreamInfo Stream { get; }
        bool CanSeek { get; }
        MediaTimestamp? Start { get; }
        MediaTimestamp? End { get; }
        bool EndKnown { get; }
        TimeSpan? Next { get; }
        ValueTask PrepareAsync(CancellationToken token);
        ValueTask SeekAsync(MediaTimestamp target, CancellationToken token);
        void Finish();
    }
}
