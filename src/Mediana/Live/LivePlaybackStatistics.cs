// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    /// <summary>Per-session totals. Skipped packets never entered the video decoder.
    /// Dropped frames and PCM blocks were decoded but replaced before the application took them.</summary>
    public readonly record struct LivePlaybackStatistics(
        long VideoPackets, long SkippedVideoPackets, long VideoRestarts,
        long DecodedFrames, long DroppedFrames, long TakenFrames,
        long AudioPackets, long DecodedAudioBlocks, long DroppedAudioBlocks, long TakenAudioBlocks);
}
