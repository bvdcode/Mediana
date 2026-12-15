// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaAudioTimeline(MatroskaCodecConfiguration configuration, MatroskaTrackClock clock)
    {
        private readonly bool sampleClock = configuration.FrameDuration.HasValue ||
            MatroskaAudioPacketSamples.HasNativeSampleCounts(configuration.Stream.Format);
        private MediaTimestamp? next;
        private MediaTimestamp? independent;

        public MediaTimestamp Advance(MediaTimestamp timestamp, MediaDuration? duration,
            in MatroskaAudioFrameTiming audio, bool sameBlock)
        {
            MediaTimestamp? expected = audio.IsDependent ? independent : next;
            if (expected is MediaTimestamp candidate && (sameBlock ||
                clock.MatchesTimestampPrecision(timestamp, candidate)))
            {
                timestamp = candidate;
            }
            if (!audio.IsDependent && audio.Samples != 0)
            {
                long durationTicks;
                if (sampleClock)
                {
                    timestamp = Align(timestamp, audio.SampleRate);
                    durationTicks = (long)audio.Samples * (timestamp.TimeBase.Denominator / audio.SampleRate);
                }
                else
                {
                    MediaDuration period = duration!.Value;
                    MediaTimestamp length = new MediaTimestamp(period.Value, period.TimeBase).ReduceClock();
                    int durationClock = length.TimeBase.Denominator;
                    int rate = audio.SampleRate % durationClock == 0 ? audio.SampleRate : durationClock;
                    timestamp = Align(timestamp, rate);
                    durationTicks = length.Rescale(timestamp.TimeBase, TimestampRounding.TowardZero).Value;
                }
                independent = timestamp;
                next = new(checked(timestamp.Value + durationTicks), timestamp.TimeBase);
            }
            return timestamp;
        }

        private static MediaTimestamp Align(MediaTimestamp timestamp, int rate) =>
            timestamp.TimeBase.Numerator == 1 && timestamp.TimeBase.Denominator % rate == 0
                ? timestamp : timestamp.AlignToTickRate(rate);
    }
}
