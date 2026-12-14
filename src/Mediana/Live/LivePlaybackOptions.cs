// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    /// <summary>Playback follows packet arrival. Audio is opt-in and may be consumed independently of video.</summary>
    public record LivePlaybackOptions
    {
        public bool EnableVideo { get; init; } = true;
        public bool EnableAudio { get; init; }
        public int? VideoStreamIndex { get; init; }
        public int? AudioStreamIndex { get; init; }

        /// <summary>Retain the most recent PCM blocks up to this duration, always keeping the newest whole block.</summary>
        public TimeSpan AudioBufferDuration { get; init; } = TimeSpan.FromMilliseconds(500);

        /// <summary>When a predictive packet has waited this long for the decoder, discard input until a
        /// codec-verified restart packet. Requires complete access units and a random access inspector.
        /// By default all predictive packets are decoded. Independently coded pictures always favor freshness.</summary>
        public TimeSpan? MaxVideoLag { get; init; }

        /// <summary>Monotonic clock for measuring packet wait time. Does not change stream timestamps.</summary>
        public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

        internal void Validate()
        {
            PlaybackOptions.ValidateSelection(EnableVideo, EnableAudio, VideoStreamIndex, AudioStreamIndex);
            ArgumentNullException.ThrowIfNull(TimeProvider);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(AudioBufferDuration, TimeSpan.Zero);
            if (MaxVideoLag is TimeSpan lag)
            {
                ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(lag, TimeSpan.Zero);
                if (!EnableVideo) { throw new ArgumentException("Video lag requires an enabled video track."); }
            }
        }
    }
}
