// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    /// <summary>Playback follows the application clock. Enabled tracks default to the first stream of their kind, if present.</summary>
    public record PlaybackOptions
    {
        public bool EnableVideo { get; init; } = true;
        public bool EnableAudio { get; init; } = true;
        public int? VideoStreamIndex { get; init; }
        public int? AudioStreamIndex { get; init; }
        public bool Loop { get; init; }
        /// <summary>Extra audio queued ahead of the video clock within each pass. PCM timestamps are unchanged.</summary>
        public TimeSpan AudioLead { get; init; }

        internal void Validate()
        {
            if (!EnableVideo && !EnableAudio)
            {
                throw new ArgumentException("Enable at least one playback track.");
            }
            if (VideoStreamIndex is < 0 || !EnableVideo && VideoStreamIndex.HasValue)
            {
                throw new ArgumentOutOfRangeException(nameof(VideoStreamIndex));
            }
            if (AudioStreamIndex is < 0 || !EnableAudio && AudioStreamIndex.HasValue)
            {
                throw new ArgumentOutOfRangeException(nameof(AudioStreamIndex));
            }
            ArgumentOutOfRangeException.ThrowIfLessThan(AudioLead, TimeSpan.Zero);
        }
    }
}
