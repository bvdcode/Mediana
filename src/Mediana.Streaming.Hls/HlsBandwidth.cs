// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal static class HlsBandwidth
    {
        public static (long Peak, long Average) Calculate(IReadOnlyList<HlsMediaSegment> segments, long? targetDurationSeconds,
            HlsBandwidthOptions? options = null)
        {
            options?.Validate();
            long targetSeconds = HlsVodPlaylist.GetTargetDuration(segments, static segment => segment.Duration, targetDurationSeconds);
            (long peak, long average, _) = Calculate(segments.Count, i => segments[i].Duration, i => segments[i].ByteLength,
                targetSeconds, options, default);
            return (peak, average);
        }

        public static (long Peak, long Average, bool HasWindow) Calculate(int count, Func<int, MediaDuration> durationAt,
            Func<int, long> bytesAt, long targetSeconds, HlsBandwidthOptions? options, CancellationToken token)
        {
            TimeBase clock = durationAt(0).TimeBase;
            Int128 totalBytes = 0;
            Int128 totalDuration = 0;
            long peak = 0;
            for (int first = 0; first < count; first++)
            {
                token.ThrowIfCancellationRequested();
                totalBytes += bytesAt(first);
                totalDuration += durationAt(first).Value;
                Int128 bytes = 0;
                Int128 duration = 0;
                for (int last = first; last < count; last++)
                {
                    token.ThrowIfCancellationRequested();
                    duration += durationAt(last).Value;
                    Int128 twiceSeconds = duration * clock.Numerator * 2;
                    if (twiceSeconds > (Int128)targetSeconds * clock.Denominator * 3)
                    {
                        break;
                    }
                    bytes += bytesAt(last);
                    if (twiceSeconds >= (Int128)targetSeconds * clock.Denominator)
                    {
                        peak = Math.Max(peak, Rate(bytes, duration, clock));
                    }
                }
            }
            bool hasWindow = peak != 0;
            if (!hasWindow)
            {
                bool shortPresentation = totalDuration * clock.Numerator * 2 < (Int128)targetSeconds * clock.Denominator;
                if (options?.PeakMode != HlsPeakBandwidthMode.EstimateShortPresentation || !shortPresentation)
                {
                    throw new NotSupportedException("The presentation has no contiguous segment set between half and one-and-a-half of TARGETDURATION; RFC 8216 peak bandwidth is undefined.");
                }
                for (int i = 0; i < count; i++)
                {
                    peak = Math.Max(peak, Rate(bytesAt(i), durationAt(i).Value, clock));
                }
                options.WarningHandler?.Invoke($"The presentation is shorter than half TARGETDURATION. BANDWIDTH is estimated from the largest complete-segment bitrate ({peak} bits/s); the RFC 8216 peak window is undefined.");
            }
            return (peak, Rate(totalBytes, totalDuration, clock), hasWindow);
        }

        private static long Rate(Int128 bytes, Int128 duration, TimeBase clock)
        {
            Int128 numerator = checked(bytes * 8 * clock.Denominator);
            Int128 denominator = duration * clock.Numerator;
            return checked((long)((numerator + denominator - 1) / denominator));
        }
    }
}
