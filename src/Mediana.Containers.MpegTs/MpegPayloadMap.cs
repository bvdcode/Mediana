// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegPayloadMap
    {
        private readonly IRandomAccessByteSource source;
        private readonly List<MpegPayloadRange> ranges = [];
        private readonly List<long> starts = [];
        private readonly List<MpegPacketMark> marks = [];
        private int nextMark;

        public MpegPayloadMap(IRandomAccessByteSource source, IReadOnlyList<MpegSystemsPacket> packets)
        {
            this.source = source;
            long offset = 0;
            foreach (MpegSystemsPacket packet in packets)
            {
                if (packet.PresentationTime is not null || packet.DecodeTime is not null)
                {
                    marks.Add(new(offset, packet.PresentationTime, packet.DecodeTime));
                }
                foreach (MpegPayloadRange range in packet.Ranges)
                {
                    starts.Add(offset);
                    ranges.Add(range);
                    offset = checked(offset + range.Length);
                }
            }
            Length = offset;
        }

        public long Length { get; }

        public MpegPacketMark TakeMark(long position)
        {
            MpegPacketMark result = default;
            while (nextMark < marks.Count && marks[nextMark].Offset <= position)
            {
                result = marks[nextMark++];
            }
            return result;
        }

        public async ValueTask<int> ReadWindowAsync(long position, Memory<byte> buffer, CancellationToken token)
        {
            int count = (int)Math.Min(buffer.Length, Length - position);
            if (count == 0) { return 0; }
            int index = FindRange(position);
            int read = 0;
            while (read < count)
            {
                MpegPayloadRange range = ranges[index];
                int offset = (int)(position + read - starts[index]);
                int take = Math.Min(count - read, range.Length - offset);
                await source.ReadExactlyAtAsync(range.Offset + offset, buffer.Slice(read, take), token).ConfigureAwait(false);
                read += take;
                index++;
            }
            return count;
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
