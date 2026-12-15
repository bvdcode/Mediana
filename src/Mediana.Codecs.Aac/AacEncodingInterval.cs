// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Codecs.Aac
{
    /// <summary>Plans bounded AAC-LC encoding on a global 1024-sample grid. Source bounds describe the exact PCM timeline.
    /// Adjacent requested intervals own disjoint whole packets, including the initial priming packet only at the source origin.</summary>
    public class AacEncodingInterval
    {
        private const int FrameSamples = 1024;
        private const int WarmupFrames = 4;
        private const int LookaheadFrames = 2;

        private AacEncodingInterval(int sampleRate, long inputFrameOffset, MediaTimeRange input, MediaTimeRange output, bool hasPackets)
        {
            SampleRate = sampleRate;
            InputFrameOffset = inputFrameOffset;
            Input = input;
            Output = output;
            HasPackets = hasPackets;
        }

        public int SampleRate { get; }
        public long InputFrameOffset { get; }
        public MediaTimeRange Input { get; }
        public MediaTimeRange Output { get; }
        public bool HasPackets { get; }
        /// <summary>Number of whole output packets, including priming at the source origin.</summary>
        public long OutputPacketCount => HasPackets
            ? Output.Duration.Value / (Output.Start.TimeBase.Denominator / SampleRate) / FrameSamples : 0;

        public static AacEncodingInterval Create(MediaTimeRange requested, MediaTimeRange source, int sampleRate) =>
            Create(requested.Start, requested.End, source, sampleRate);

        /// <summary>Map each boundary independently onto the source sample grid. The boundaries
        /// may come from different tracks and need not share a representable clock.</summary>
        public static AacEncodingInterval Create(MediaTimestamp requestedStart, MediaTimestamp requestedEnd,
            MediaTimeRange source, int sampleRate)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
            if (requestedEnd.CompareTo(requestedStart) < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(requestedEnd));
            }
            TimeBase clock = TimeBase.Common(source.Start.ReduceClock().TimeBase, source.End.ReduceClock().TimeBase,
                new(1, sampleRate));
            long origin = source.Start.Rescale(clock, TimestampRounding.TowardZero).Value;
            long sourceEnd = source.End.Rescale(clock, TimestampRounding.TowardZero).Value;
            long sampleTicks = clock.Denominator / sampleRate;
            long sourceTicks = checked(sourceEnd - origin);
            if (sourceTicks % sampleTicks != 0)
            { throw new ArgumentException("AAC source bounds must describe a whole number of PCM samples.", nameof(source)); }
            long samples = sourceTicks / sampleTicks;
            MediaTimestamp start = Clamp(requestedStart, source);
            MediaTimestamp end = Clamp(requestedEnd, source);
            long startTick = start.Rescale(clock, TimestampRounding.Ceiling).Value;
            long endTick = end.Rescale(clock, TimestampRounding.Ceiling).Value;
            long frameTicks = checked(FrameSamples * sampleTicks);
            long first = Ceiling(checked(startTick - origin), frameTicks);
            long exclusiveEnd = Ceiling(checked(endTick - origin), frameTicks);
            bool nonempty = end.CompareTo(start) > 0;
            bool priming = nonempty && start == source.Start;
            bool hasPackets = nonempty && (first < exclusiveEnd || priming);
            if (!hasPackets)
            {
                MediaTimeRange empty = new(start, start);
                return new(sampleRate, 0, empty, empty, false);
            }
            long inputFrame = Math.Max(0, first - WarmupFrames);
            long inputEnd = (long)Int128.Min(samples, ((Int128)exclusiveEnd + LookaheadFrames) * FrameSamples);
            return new(sampleRate, inputFrame,
                new(At(inputFrame * FrameSamples), At(inputEnd)),
                new(At(priming ? -FrameSamples : checked(first * FrameSamples)), At(checked(exclusiveEnd * FrameSamples))), true);

            MediaTimestamp At(long sample) => new(checked(origin + checked(sample * sampleTicks)), clock);
        }

        private static MediaTimestamp Clamp(MediaTimestamp timestamp, MediaTimeRange range)
        {
            if (timestamp.CompareTo(range.Start) < 0) { return range.Start; }
            return timestamp.CompareTo(range.End) > 0 ? range.End : timestamp;
        }

        private static long Ceiling(long value, long divisor) => value / divisor + (value % divisor == 0 ? 0 : 1);
    }
}
