// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.MpegTs;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    /// <summary>One MPEG-TS rendition. Select a video track and optionally one audio track.
    /// Automatic mode prefers compatible compressed packets. Supply encoding settings for tracks that may need conversion.</summary>
    public record HlsVodOptions
    {
        public HlsPlanningOptions Planning { get; init; } = new();
        /// <summary>Hard duration limit, including a copied audio tail. May require a shorter interval or video encoding.</summary>
        public MediaDuration? MaximumSegmentDuration { get; init; }
        /// <summary>MaximumOutputBytes applies independently to every segment. Copy requires a proven fit.</summary>
        public MpegTsWriteOptions Transport { get; init; } = new();
        public int VideoStreamIndex { get; init; }
        public int? AudioStreamIndex { get; init; }
        public HlsTrackMode VideoMode { get; init; }
        public HlsTrackMode AudioMode { get; init; }
        /// <summary>Constrain the rendition to progressive 8-bit AVC 4:2:0 and mono or stereo AAC-LC.</summary>
        public bool BrowserCompatible { get; init; }
        public bool RequireAac { get; init; }
        public HlsAvcPreparation? AvcPreparation { get; init; }
        public HlsAvcEncoding? VideoEncoding { get; init; }
        public HlsAacEncoding? AudioEncoding { get; init; }
        /// <summary>Resolve PCM format and timing from the selected track when AAC conversion is needed.</summary>
        public HlsAacPreparation? AacPreparation { get; init; }
        public MediaOpenOptions Input { get; init; } = new();

        internal void Validate()
        {
            ArgumentNullException.ThrowIfNull(Planning);
            ArgumentNullException.ThrowIfNull(Transport);
            ArgumentNullException.ThrowIfNull(Input);
            Planning.Validate();
            Input.Validate();
            if (AvcPreparation is not null)
            {
                ArgumentNullException.ThrowIfNull(AvcPreparation.Engine);
                ArgumentNullException.ThrowIfNull(AvcPreparation.Encoder);
                ArgumentNullException.ThrowIfNull(AvcPreparation.Preparation);
                if (VideoEncoding is not null)
                {
                    throw new ArgumentException("Select either automatic AVC preparation or an explicit video encoding.");
                }
            }
            if (AacPreparation is not null)
            {
                ArgumentNullException.ThrowIfNull(AacPreparation.Engine);
                ArgumentNullException.ThrowIfNull(AacPreparation.Encoder);
                if (AudioEncoding is not null || !AudioStreamIndex.HasValue)
                {
                    throw new ArgumentException("Automatic AAC preparation requires an audio stream index and no explicit audio encoding.");
                }
            }
            if (!Enum.IsDefined(VideoMode)) { throw new ArgumentOutOfRangeException(nameof(VideoMode)); }
            if (!Enum.IsDefined(AudioMode)) { throw new ArgumentOutOfRangeException(nameof(AudioMode)); }
            if (MaximumSegmentDuration is MediaDuration maximum)
            {
                maximum.TimeBase.Validate();
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum.Value);
            }
            if (AudioStreamIndex.HasValue && AudioEncoding is not null && AudioStreamIndex != AudioEncoding.SourceStreamIndex)
            {
                throw new ArgumentException("The AAC decoder must address the selected audio stream.", nameof(AudioEncoding));
            }
        }
    }
}
