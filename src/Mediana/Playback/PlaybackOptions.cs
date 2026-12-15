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
        /// <summary>Pairs the selected mono stream (left) with this mono stream (right).
        /// Requires indexed tracks at the same sample rate. Output is interleaved float32 stereo.</summary>
        public int? RightAudioStreamIndex { get; init; }
        public bool Loop { get; init; }
        /// <summary>Positive values queue audio ahead. Negative values delay delivery. PCM timestamps are unchanged.</summary>
        public TimeSpan AudioLead { get; init; }

        internal void Validate()
        {
            ValidateSelection(EnableVideo, EnableAudio, VideoStreamIndex, AudioStreamIndex);
            if (RightAudioStreamIndex is int right && (!EnableAudio || right < 0 || right == AudioStreamIndex))
            {
                throw new ArgumentOutOfRangeException(nameof(RightAudioStreamIndex));
            }
            ArgumentOutOfRangeException.ThrowIfEqual(AudioLead, TimeSpan.MinValue);
        }

        internal static void ValidateSelection(bool video, bool audio, int? videoIndex, int? audioIndex)
        {
            if (!video && !audio)
            {
                throw new ArgumentException("Enable at least one playback track.");
            }
            if (videoIndex is < 0 || !video && videoIndex.HasValue)
            {
                throw new ArgumentOutOfRangeException(nameof(VideoStreamIndex));
            }
            if (audioIndex is < 0 || !audio && audioIndex.HasValue)
            {
                throw new ArgumentOutOfRangeException(nameof(AudioStreamIndex));
            }
        }
    }
}
