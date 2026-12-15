// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Processing.Audio;

namespace Mediana
{
    internal class PlaybackAudioTrack(EncodedStreamInfo stream, MediaTimeRange? range, MediaReadBudget budget,
        MediaDecodePipeline<AudioFrame> pipeline, MediaBufferAllocator allocator)
        : PlaybackTrack<AudioFrame>(stream, range, new(pipeline, budget)), IPlaybackAudio
    {
        public EncodedStreamInfo? RightStream => null;
        AudioFrame IPlaybackAudio.Take(CancellationToken token) => Take();

        protected override (MediaTimestamp Start, MediaDuration Duration) Timing(AudioFrame frame) =>
            (frame.Timestamp ?? throw new NotSupportedException("Audio playback requires timestamps."), frame.Duration);

        protected override AudioFrame? Clip(AudioFrame frame, MediaTimestamp start, MediaTimestamp end, CancellationToken token)
        {
            int rate = frame.Format.SampleRate;
            AudioSampleClock clock = new(frame.Timestamp, rate, rate);
            int first = (int)Math.Min(clock.PositionAtOrAfter(start), frame.SamplesPerChannel);
            int after = (int)Math.Min(clock.PositionAtOrAfter(end), frame.SamplesPerChannel);
            if (after <= first)
            {
                return null;
            }
            return AudioTrimmer.Select(frame, first, after - first, clock.AtOutput(first), allocator, token);
        }
    }
}
