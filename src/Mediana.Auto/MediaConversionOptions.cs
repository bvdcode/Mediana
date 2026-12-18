// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana
{
    public record MediaConversionOptions(MediaOutputFormat Format) : MediaRenditionOptions
    {
        public TimeSpan Start { get; init; }
        public TimeSpan? Duration { get; init; }

        internal bool AudioOnly => Format switch
        {
            MediaOutputFormat.Mp3 or MediaOutputFormat.Wave or MediaOutputFormat.M4a => true,
            MediaOutputFormat.Mp4 or MediaOutputFormat.MpegTs => false,
            _ => throw new ArgumentOutOfRangeException(nameof(Format))
        };

        internal void ValidateOutput()
        {
            Validate();
            ArgumentOutOfRangeException.ThrowIfLessThan(Start, TimeSpan.Zero);
            if (Duration <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(Duration));
            }
            if (AudioOnly && (!IncludeAudio || Resize || EncodeVideo || VideoStreamIndex.HasValue))
            {
                throw new ArgumentException("Audio-only output requires audio and cannot apply video settings.");
            }
            if (Format == MediaOutputFormat.Wave && EncodeAudio)
            {
                throw new ArgumentException("PCM WAVE output preserves source channels and uses 16-bit samples.");
            }
        }

        internal MediaTimeRange? Selection(MediaDuration? sourceDuration)
        {
            if (Start == TimeSpan.Zero && Duration is null)
            {
                return null;
            }
            MediaTimestamp start = new(Start.Ticks, TimeBase.TimeSpanTicks);
            MediaTimestamp end = (Duration, sourceDuration) switch
            {
                (TimeSpan length, _) => new((Start + length).Ticks, TimeBase.TimeSpanTicks),
                (null, MediaDuration duration) => new(duration.Value, duration.TimeBase),
                _ => throw new NotSupportedException("Specify a duration when the input has no known end.")
            };
            if (start.CompareTo(end) >= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(Start));
            }
            return new(start.ReduceClock(), end.ReduceClock());
        }
    }
}
