// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana
{
    public partial class PlaybackSession
    {
        /// <summary>Repeat at the next end of playback. Use RewindAsync to restart an ended session.</summary>
        public bool Loop
        {
            get;
            set
            {
                Enter();
                try
                {
                    RequireActive();
                    if (value && !CanRewind)
                    {
                        throw new NotSupportedException("Looping requires playback that can rewind.");
                    }
                    field = value;
                }
                finally
                {
                    Exit();
                }
            }
        }

        /// <summary>Adjusts future audio delivery without changing timestamps or replaying queued PCM.
        /// Positive values queue audio ahead. Negative values delay it and extend the pass through the audio tail.</summary>
        public TimeSpan AudioLead
        {
            get;
            set
            {
                ArgumentOutOfRangeException.ThrowIfEqual(value, TimeSpan.MinValue);
                Enter();
                try
                {
                    RequireActive();
                    if (Duration.HasValue && (value < TimeSpan.Zero || field < TimeSpan.Zero))
                    {
                        Duration = (video?.EndKnown ?? true) && (audio?.EndKnown ?? true) ? GetDuration(value) : null;
                    }
                    field = value;
                }
                finally
                {
                    Exit();
                }
            }
        }

        private TimeSpan GetDuration(TimeSpan lead)
        {
            if (Origin is not MediaTimestamp origin)
            {
                return TimeSpan.Zero;
            }
            TimeSpan start = PlaybackClock.At(origin);
            TimeSpan videoEnd = video?.End is MediaTimestamp v && v.CompareTo(origin) > 0
                ? PlaybackClock.At(v) - start : TimeSpan.Zero;
            if (audio?.End is not MediaTimestamp a || a.CompareTo(origin) <= 0)
            {
                return videoEnd;
            }
            TimeSpan audioEnd = PlaybackClock.At(a) - start;
            if (lead < TimeSpan.Zero)
            {
                audioEnd -= lead;
            }
            return audioEnd > videoEnd ? audioEnd : videoEnd;
        }
    }
}
