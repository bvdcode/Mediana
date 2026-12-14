// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.MpegTs
{
    internal class MpegPayloadMap
    {
        private readonly List<MpegPayloadRange> ranges = [];
        private readonly List<long> starts = [];
        private readonly List<MpegPacketMark> marks = [];
        private int nextMark;

        public long Length { get; private set; }

        public void Append(MpegSystemsPacket packet)
        {
            if (packet.PresentationTime is not null || packet.DecodeTime is not null)
            {
                marks.Add(new(Length, packet.PresentationTime, packet.DecodeTime));
            }
            foreach (MpegPayloadRange range in packet.Ranges)
            {
                starts.Add(Length);
                ranges.Add(range);
                Length = checked(Length + range.Length);
            }
        }

        public MpegPacketMark TakeMark(long position)
        {
            MpegPacketMark result = default;
            while (nextMark < marks.Count && marks[nextMark].Offset <= position)
            {
                result = marks[nextMark++];
            }
            return result;
        }

        public MpegPayloadRange[] Slice(long start, int length)
        {
            int index = FindRange(start);
            MpegPayloadRange range = ranges[index];
            int offset = (int)(start - starts[index]);
            if (length <= range.Length - offset)
            {
                return [new(range.Offset + offset, length)];
            }
            List<MpegPayloadRange> result = [];
            while (length != 0)
            {
                range = ranges[index++];
                int count = Math.Min(range.Length - offset, length);
                result.Add(new(range.Offset + offset, count));
                offset = 0;
                length -= count;
            }
            return result.ToArray();
        }

        private int FindRange(long position)
        {
            int index = starts.BinarySearch(position);
            return index < 0 ? ~index - 1 : index;
        }
    }
}
