// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal class H264ScalingLists : IEquatable<H264ScalingLists>
    {
        private const int FourByFourListCount = 6;
        private const int MaximumListCount = 12;
        private static readonly byte[][] defaultLists = CreateDefaults();
        private readonly byte[]?[] lists;

        private H264ScalingLists(byte[]?[] lists) => this.lists = lists;

        public static H264ScalingLists Read(ref H264BitReader bits, int chromaFormat, bool transform8x8)
        {
            int count = transform8x8 ? (chromaFormat == 3 ? MaximumListCount : 8) : FourByFourListCount;
            byte[]?[] lists = new byte[MaximumListCount][];
            for (int index = 0; index < count; index++)
            {
                if (bits.ReadFlag())
                {
                    lists[index] = ReadList(ref bits, index);
                }
            }
            return new(lists);
        }

        public static ReadOnlySpan<byte> Resolve(H264ScalingLists? sequence, H264ScalingLists? picture, int index)
        {
            if (picture is null)
            {
                return sequence is null ? [] : sequence.ResolveSequence(index);
            }
            while (picture.lists[index] is null)
            {
                if (IsGroupStart(index))
                {
                    return sequence is null ? Default(index) : sequence.ResolveSequence(index);
                }
                index = Previous(index);
            }
            return picture.lists[index]!;
        }

        private byte[] ResolveSequence(int index)
        {
            while (lists[index] is null)
            {
                if (IsGroupStart(index))
                {
                    return Default(index);
                }
                index = Previous(index);
            }
            return lists[index]!;
        }

        private static byte[] ReadList(ref H264BitReader bits, int index)
        {
            bool small = index < FourByFourListCount;
            ReadOnlySpan<int> scan = small ? H264CoefficientScans.FourByFour(false) : H264CoefficientScans.EightByEight(false);
            byte[] list = new byte[scan.Length];
            int previous = 8;
            int next = 8;
            for (int position = 0; position < list.Length; position++)
            {
                if (next != 0)
                {
                    next = (previous + bits.ReadSe(-128, 127)) & 255;
                    if (position == 0 && next == 0)
                    {
                        return Default(index);
                    }
                }
                int value = next == 0 ? previous : next;
                list[scan[position]] = (byte)value;
                previous = value;
            }
            return list.AsSpan().ContainsAnyExcept((byte)16) ? list : [];
        }

        // ITU-T H.264, Table 7-2.
        private static bool IsGroupStart(int index) => index is 0 or 3 or 6 or 7;
        private static int Previous(int index) => index - (index < FourByFourListCount ? 1 : 2);
        private static byte[] Default(int index) => defaultLists[index switch
        {
            < 3 => 0,
            < FourByFourListCount => 1,
            _ => 2 + (index & 1)
        }];

        // ITU-T H.264, Tables 7-3 and 7-4.
        private static byte[][] CreateDefaults() =>
        [
            ToRaster([6, 13, 13, 20, 20, 20, 28, 28, 28, 28, 32, 32, 32, 37, 37, 42]),
            ToRaster([10, 14, 14, 20, 20, 20, 24, 24, 24, 24, 27, 27, 27, 30, 30, 34]),
            ToRaster([
                6, 10, 10, 13, 11, 13, 16, 16, 16, 16, 18, 18, 18, 18, 18, 23,
                23, 23, 23, 23, 23, 25, 25, 25, 25, 25, 25, 25, 27, 27, 27, 27,
                27, 27, 27, 27, 29, 29, 29, 29, 29, 29, 29, 31, 31, 31, 31, 31,
                31, 33, 33, 33, 33, 33, 36, 36, 36, 36, 38, 38, 38, 40, 40, 42]),
            ToRaster([
                9, 13, 13, 15, 13, 15, 17, 17, 17, 17, 19, 19, 19, 19, 19, 21,
                21, 21, 21, 21, 21, 22, 22, 22, 22, 22, 22, 22, 24, 24, 24, 24,
                24, 24, 24, 24, 25, 25, 25, 25, 25, 25, 25, 27, 27, 27, 27, 27,
                27, 28, 28, 28, 28, 28, 30, 30, 30, 30, 32, 32, 32, 33, 33, 35])
        ];

        private static byte[] ToRaster(ReadOnlySpan<byte> scanned)
        {
            ReadOnlySpan<int> scan = scanned.Length == 16
                ? H264CoefficientScans.FourByFour(false) : H264CoefficientScans.EightByEight(false);
            byte[] result = new byte[scanned.Length];
            for (int index = 0; index < result.Length; index++)
            {
                result[scan[index]] = scanned[index];
            }
            return result;
        }

        public bool Equals(H264ScalingLists? other)
        {
            if (ReferenceEquals(this, other)) { return true; }
            if (other is null) { return false; }
            for (int index = 0; index < lists.Length; index++)
            {
                byte[]? left = lists[index];
                byte[]? right = other.lists[index];
                if ((left is null) != (right is null) || !left.AsSpan().SequenceEqual(right))
                {
                    return false;
                }
            }
            return true;
        }

        public override bool Equals(object? obj) => obj is H264ScalingLists value && Equals(value);

        public override int GetHashCode()
        {
            HashCode hash = new();
            foreach (byte[]? list in lists)
            {
                hash.Add(list?.Length);
                hash.AddBytes(list);
            }
            return hash.ToHashCode();
        }
    }
}
