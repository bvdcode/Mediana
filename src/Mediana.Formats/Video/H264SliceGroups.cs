// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Formats.Video
{
    internal class H264SliceGroups(int count, int type, int[] entries, byte[] explicitMap, bool reverse, int changeRate)
    {
        public int Count { get; } = count;

        public static H264SliceGroups Read(ref H264BitReader bits, int count, H264SequenceParameterSet sequence)
        {
            int width = sequence.WidthInMbs;
            int size = checked(width * sequence.HeightInMapUnits);
            int type = bits.ReadUe(6, "slice_group_map_type");
            int[] entries = [];
            byte[] explicitMap = [];
            bool reverse = false;
            int rate = 0;
            switch (type)
            {
                case 0:
                    entries = new int[count];
                    for (int group = 0; group < count; group++)
                    {
                        entries[group] = bits.ReadUe(size - 1, "run_length_minus1") + 1;
                    }
                    break;
                case 1:
                    break;
                case 2:
                    entries = new int[2 * (count - 1)];
                    for (int index = 0; index < entries.Length; index += 2)
                    {
                        int first = bits.ReadUe(size - 1, "top_left");
                        int last = bits.ReadUe(size - 1, "bottom_right");
                        if (first > last || first % width > last % width)
                        {
                            throw new InvalidDataException("The H.264 foreground slice group rectangle is invalid.");
                        }
                        entries[index] = first;
                        entries[index + 1] = last;
                    }
                    break;
                case 3 or 4 or 5:
                    if (count != 2)
                    {
                        throw new InvalidDataException("An H.264 changing slice group map requires two groups.");
                    }
                    reverse = bits.ReadFlag();
                    rate = bits.ReadUe(size - 1, "slice_group_change_rate_minus1") + 1;
                    break;
                case 6:
                    if (bits.ReadUe(size - 1, "pic_size_in_map_units_minus1") != size - 1)
                    {
                        throw new InvalidDataException("The explicit H.264 slice group map does not cover the picture.");
                    }
                    int indexBits = BitOperations.Log2((uint)(count - 1)) + 1;
                    if ((long)size * indexBits > bits.MaximumRemainingBits)
                    {
                        throw new InvalidDataException("The explicit H.264 slice group map is truncated.");
                    }
                    explicitMap = new byte[size];
                    for (int index = 0; index < size; index++)
                    {
                        uint group = bits.ReadBits(indexBits);
                        if (group >= count)
                        {
                            throw new InvalidDataException("The explicit H.264 slice group map contains an invalid group.");
                        }
                        explicitMap[index] = (byte)group;
                    }
                    break;
                default:
                    throw new InvalidDataException("Invalid H.264 slice group map type.");
            }
            return new(count, type, entries, explicitMap, reverse, rate);
        }

        public int ReadChangeCycle(ref H264BitReader bits, H264SequenceParameterSet sequence)
        {
            if (changeRate == 0)
            {
                return 0;
            }
            int size = checked(sequence.WidthInMbs * sequence.HeightInMapUnits);
            int maximum = 1 + (size - 1) / changeRate;
            uint cycle = bits.ReadBits(BitOperations.Log2((uint)maximum) + 1);
            if (cycle > maximum)
            {
                throw new InvalidDataException("The H.264 slice group change cycle exceeds the picture.");
            }
            return (int)cycle;
        }

        public void WriteMap(Span<byte> map, int width, int height, int cycle)
        {
            switch (type)
            {
                case 0:
                    int offset = 0;
                    while (offset < map.Length)
                    {
                        for (int group = 0; group < Count && offset < map.Length; group++)
                        {
                            int length = Math.Min(entries[group], map.Length - offset);
                            map.Slice(offset, length).Fill((byte)group);
                            offset += length;
                        }
                    }
                    break;
                case 1:
                    for (int row = 0; row < height; row++)
                    {
                        int phase = row * Count / 2;
                        for (int column = 0; column < width; column++)
                        {
                            map[row * width + column] = (byte)((column + phase) % Count);
                        }
                    }
                    break;
                case 2:
                    map.Fill((byte)(Count - 1));
                    for (int group = Count - 2; group >= 0; group--)
                    {
                        (int top, int left) = Math.DivRem(entries[group * 2], width);
                        (int bottom, int right) = Math.DivRem(entries[group * 2 + 1], width);
                        for (int row = top; row <= bottom; row++)
                        {
                            map.Slice(row * width + left, right - left + 1).Fill((byte)group);
                        }
                    }
                    break;
                case 3:
                    WriteBoxOut(map, width, height, GroupZeroSize(map.Length, cycle));
                    break;
                case 4 or 5:
                    WriteOrdered(map, width, height, GroupZeroSize(map.Length, cycle));
                    break;
                case 6:
                    explicitMap.CopyTo(map);
                    break;
                default:
                    throw new InvalidDataException("Invalid H.264 slice group map type.");
            }
        }

        private int GroupZeroSize(int size, int cycle) => (int)Math.Min((long)cycle * changeRate, size);

        private void WriteOrdered(Span<byte> map, int width, int height, int size)
        {
            int split = reverse ? map.Length - size : size;
            byte upper = reverse ? (byte)1 : (byte)0;
            byte lower = (byte)(1 - upper);
            if (type == 4)
            {
                map[..split].Fill(upper);
                map[split..].Fill(lower);
                return;
            }
            for (int column = 0; column < width; column++)
            {
                int start = column * height;
                for (int row = 0; row < height; row++)
                {
                    map[row * width + column] = start + row < split ? upper : lower;
                }
            }
        }

        private void WriteBoxOut(Span<byte> map, int width, int height, int size)
        {
            map.Fill(1);
            int direction = reverse ? 1 : 0;
            int x = (width - direction) / 2;
            int y = (height - direction) / 2;
            int left = x, right = x, top = y, bottom = y;
            int dx = direction - 1;
            int dy = direction;
            while (size > 0)
            {
                ref byte group = ref map[y * width + x];
                if (group != 0)
                {
                    group = 0;
                    size--;
                }
                if (dx == -1 && x == left)
                {
                    x = left = Math.Max(left - 1, 0);
                    (dx, dy) = (0, 2 * direction - 1);
                }
                else if (dx == 1 && x == right)
                {
                    x = right = Math.Min(right + 1, width - 1);
                    (dx, dy) = (0, 1 - 2 * direction);
                }
                else if (dy == -1 && y == top)
                {
                    y = top = Math.Max(top - 1, 0);
                    (dx, dy) = (1 - 2 * direction, 0);
                }
                else if (dy == 1 && y == bottom)
                {
                    y = bottom = Math.Min(bottom + 1, height - 1);
                    (dx, dy) = (2 * direction - 1, 0);
                }
                else
                {
                    x += dx;
                    y += dy;
                }
            }
        }
    }
}
