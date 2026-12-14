// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    /// <summary>VP9 superframe member extents, obtained from at most 34 trailing bytes.</summary>
    public static class Vp9SuperframeIndex
    {
        public const int MaximumFrames = 8;
        public const int MaximumIndexBytes = 2 + MaximumFrames * sizeof(uint);

        internal static bool HasIndexMarker(ReadOnlySpan<byte> tail) => !tail.IsEmpty && GetIndexLength(tail[^1]) != 0;

        /// <summary>Number of trailing bytes to inspect for a possible superframe index, or zero for a plain frame.
        /// The leading marker and member sizes still require validation by Read.</summary>
        public static int GetIndexLength(byte lastByte)
        {
            if ((lastByte & 0xe0) != 0xc0)
            {
                return 0;
            }
            int members = (lastByte & 7) + 1;
            int width = ((lastByte >> 3) & 3) + 1;
            return 2 + members * width;
        }

        internal static int ReadMemberSize(ReadOnlySpan<byte> index, int member)
        {
            int width = ((index[0] >> 3) & 3) + 1;
            int start = 1 + member * width;
            uint length = 0;
            for (int b = 0; b < width; b++)
            {
                length |= (uint)index[start + b] << (b * 8);
            }
            if (length == 0 || length > int.MaxValue)
            {
                throw new InvalidDataException("Invalid VP9 superframe member size.");
            }
            return (int)length;
        }

        public static int Read(ReadOnlySpan<byte> tail, int packetLength, Span<Range> frames)
        {
            if (packetLength <= 0 || tail.IsEmpty) { throw new InvalidDataException("A VP9 packet must contain a coded frame."); }
            if (frames.Length < MaximumFrames) { throw new ArgumentException("VP9 superframe indexing requires eight range slots.", nameof(frames)); }
            byte marker = tail[^1];
            int indexLength = GetIndexLength(marker);
            int count = (marker & 7) + 1;
            if (indexLength == 0 || indexLength > packetLength) { frames[0] = 0..packetLength; return 1; }
            if (tail.Length < indexLength) { throw new ArgumentException("The VP9 packet tail does not contain its complete superframe index.", nameof(tail)); }
            ReadOnlySpan<byte> index = tail[^indexLength..];
            if (index[0] != marker) { frames[0] = 0..packetLength; return 1; }
            int payloadLength = packetLength - indexLength, offset = 0;
            for (int i = 0; i < count; i++)
            {
                int length = ReadMemberSize(index, i);
                if (length > payloadLength - offset) { throw new InvalidDataException("A VP9 superframe size exceeds its packet payload."); }
                int end = checked(offset + length);
                frames[i] = offset..end;
                offset = end;
            }
            if (offset != payloadLength) { throw new InvalidDataException("VP9 superframe sizes do not cover the packet payload."); }
            return count;
        }
    }
}
