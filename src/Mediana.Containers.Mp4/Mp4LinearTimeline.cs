// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.Mp4
{
    internal readonly record struct Mp4LinearTimeline(TimeBase TimeBase, int Scale, Int128 Offset, long DecodeTimeLead)
    {
        public static Mp4LinearTimeline Identity(TimeBase timeBase) => new(timeBase, 1, 0, 0);

        public static Mp4LinearTimeline Create(TimeBase mediaTimeBase, IReadOnlyList<Mp4Edit> edits, long decodeTimeLead) =>
            Resolve(mediaTimeBase, edits, decodeTimeLead, out string? reason) ?? throw new NotSupportedException(reason);

        internal static Mp4LinearTimeline? Resolve(TimeBase mediaTimeBase, IReadOnlyList<Mp4Edit> edits,
            long decodeTimeLead, out string? restriction)
        {
            restriction = null;
            if (edits.Count == 0)
            {
                return new(mediaTimeBase, 1, 0, decodeTimeLead);
            }
            int mediaIndex = edits.Count == 2 && edits[0].MediaTime == -1 ? 1 : 0;
            if (edits.Count != mediaIndex + 1 || edits[mediaIndex].MediaTime < 0 ||
                edits.Any(edit => edit.Rate != 65536))
            {
                restriction = "Linear movie timestamps require one unit-rate media edit, optionally preceded by one empty edit.";
                return null;
            }
            Int128 delayNumerator = 0;
            int delayDenominator = 1;
            if (mediaIndex == 1)
            {
                MediaDuration delay = edits[0].Duration;
                delayNumerator = (Int128)delay.Value * delay.TimeBase.Numerator;
                int divisor = GreatestCommonDivisor((int)(delayNumerator % delay.TimeBase.Denominator),
                    delay.TimeBase.Denominator);
                delayNumerator /= divisor;
                delayDenominator = delay.TimeBase.Denominator / divisor;
            }
            int mediaDenominator = mediaTimeBase.Denominator;
            long denominator = (long)mediaDenominator / GreatestCommonDivisor(mediaDenominator, delayDenominator)
                * delayDenominator;
            if (denominator > int.MaxValue)
            {
                restriction = "The exact linear movie time base exceeds the signed 32-bit range.";
                return null;
            }
            int scale = (int)denominator / mediaDenominator;
            Int128 offset = delayNumerator * (denominator / delayDenominator)
                - (Int128)edits[mediaIndex].MediaTime * scale;
            return new(new TimeBase(1, (int)denominator), scale, offset, decodeTimeLead);
        }

        public MediaTimestamp Map(long value) => new(checked((long)((Int128)value * Scale + Offset)), TimeBase);

        public MediaTimestamp MapDecode(long value) => Map(checked(value - DecodeTimeLead));

        public MediaDuration MapDuration(long value) => new(checked(value * Scale), TimeBase);

        public Int128 UnmapFloor(MediaTimestamp target) => Unmap(target, 1);

        public Int128 UnmapCeiling(MediaTimestamp target) => -Unmap(target, -1);

        private Int128 Unmap(MediaTimestamp target, int sign)
        {
            target.TimeBase.Validate();
            Int128 numerator = (Int128)target.Value * target.TimeBase.Numerator * TimeBase.Denominator;
            Int128 denominator = (Int128)target.TimeBase.Denominator * TimeBase.Numerator;
            return FloorDivide(FloorDivide(sign * numerator, denominator) - sign * Offset, Scale);
        }

        private static Int128 FloorDivide(Int128 numerator, Int128 denominator)
        {
            Int128 quotient = numerator / denominator;
            return numerator % denominator < 0 ? quotient - 1 : quotient;
        }

        private static int GreatestCommonDivisor(int a, int b)
        {
            while (b != 0)
            {
                (a, b) = (b, a % b);
            }
            return a;
        }
    }
}
