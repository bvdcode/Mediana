// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    internal static class MpegSystemsVideoIndex
    {
        private const int Intra = 1;
        private const int Predictive = 2;
        private const int Bidirectional = 3;
        private const int DcOnly = 4;

        public static async ValueTask<MpegSystemsTrackIndex> BuildAsync(MpegPayloadMap payload, MpegSystemsTrack track,
            bool mpeg2, MediaBufferAllocator allocator, CancellationToken token)
        {
            IReadOnlyList<MpegPictureAccessUnit> units = await new MpegPictureScanner(payload, mpeg2)
                .ScanAsync(allocator, token).ConfigureAwait(false);
            List<int> display = OrderPictures(units, token);
            TimeBase clock = MpegSystemsTrack.Clock;
            foreach (MpegPictureAccessUnit unit in units)
            {
                clock = TimeBase.Common(clock, unit.FieldClock);
            }
            MpegFramedTimeline timeline = new(clock, OpeningTimestamp(units, display, clock));
            MediaTimestamp[] timestamps = new MediaTimestamp[units.Count];
            List<ContainerVideoPresentationUnit> pictures = new(display.Count);
            foreach (int index in display)
            {
                token.ThrowIfCancellationRequested();
                MpegPictureAccessUnit unit = units[index];
                MediaDuration duration = DisplayDuration(unit);
                MediaTimestamp timestamp = timeline.Add(duration, Mark(units, index, clock));
                timestamps[index] = timestamp;
                if (unit.PictureStructure != 3)
                {
                    timestamps[index + 1] = new(checked(timestamp.Value +
                        MpegFramedTimeline.Ticks(new(1, unit.FieldClock), clock)), clock);
                }
                pictures.Add(new(index, 0, timestamp, duration));
            }
            List<MpegSystemsPacket> packets = new(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                MpegPictureAccessUnit unit = units[i];
                int length = checked((int)(unit.End - unit.Start));
                MpegPayloadRange[] ranges = payload.Slice(unit.Start, length);
                packets.Add(new(track.Stream.StreamIndex, ranges[0].Offset, ranges, length, timestamps[i], unit.Mark.DecodeTime,
                    unit.HasSequence && unit.CodingType == Intra, new(unit.Fields, unit.FieldClock)));
            }
            return new(packets, pictures, timeline.Presentation, framed: true);
        }

        private static List<int> OrderPictures(IReadOnlyList<MpegPictureAccessUnit> units, CancellationToken token)
        {
            List<int> display = new(units.Count);
            int delayedReference = -1;
            for (int i = 0; i < units.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                MpegPictureAccessUnit unit = units[i];
                if (unit.CodingType is Bidirectional or DcOnly)
                {
                    display.Add(i);
                }
                else
                {
                    if (delayedReference >= 0) { display.Add(delayedReference); }
                    delayedReference = i;
                }
                if (unit.PictureStructure != 3)
                {
                    if (++i >= units.Count || !Complementary(unit, units[i]))
                    {
                        throw new InvalidDataException("MPEG-2 field pictures must form complementary pairs.");
                    }
                }
            }
            if (delayedReference >= 0) { display.Add(delayedReference); }
            return display;
        }

        private static bool Complementary(MpegPictureAccessUnit first, MpegPictureAccessUnit second) =>
            second.PictureStructure is 1 or 2 && first.PictureStructure != second.PictureStructure &&
            first.TemporalReference == second.TemporalReference && first.FieldClock == second.FieldClock &&
            (first.CodingType == second.CodingType || first.CodingType == Intra && second.CodingType == Predictive);

        private static MediaDuration DisplayDuration(MpegPictureAccessUnit unit) =>
            new(unit.PictureStructure == 3 ? unit.Fields : 2, unit.FieldClock);

        private static MediaTimestamp? Mark(IReadOnlyList<MpegPictureAccessUnit> units, int index, TimeBase clock)
        {
            MpegPictureAccessUnit unit = units[index];
            if (unit.Mark.PresentationTime is MediaTimestamp time) { return time; }
            if (unit.PictureStructure == 3 || units[index + 1].Mark.PresentationTime is not MediaTimestamp field)
            {
                return null;
            }
            long start = field.Rescale(clock, TimestampRounding.TowardZero).Value -
                MpegFramedTimeline.Ticks(new(1, unit.FieldClock), clock);
            return new(start, clock);
        }

        private static long OpeningTimestamp(IReadOnlyList<MpegPictureAccessUnit> units, List<int> display, TimeBase clock)
        {
            long elapsed = 0;
            foreach (int index in display)
            {
                if (Mark(units, index, clock) is MediaTimestamp stamp)
                {
                    return checked(stamp.Rescale(clock, TimestampRounding.TowardZero).Value - elapsed);
                }
                elapsed = checked(elapsed + MpegFramedTimeline.Ticks(DisplayDuration(units[index]), clock));
            }
            return 0;
        }
    }
}
