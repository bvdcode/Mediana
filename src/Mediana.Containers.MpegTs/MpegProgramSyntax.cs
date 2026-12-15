// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.MpegTs
{
    internal static class MpegProgramSyntax
    {
        public static byte ReadId(ReadOnlySpan<byte> header)
        {
            if (header[0] != 0 || header[1] != 0 || header[2] != 1 || header[3] < 0xb9)
            {
                throw new InvalidDataException("Invalid MPEG program stream start code.");
            }
            return header[3];
        }

        public static int FindPacketStart(ReadOnlySpan<byte> data)
        {
            int cursor = 0;
            while (cursor <= data.Length - 4)
            {
                int next = data[cursor..^1].IndexOf((ReadOnlySpan<byte>)[0, 0, 1]);
                if (next < 0) { break; }
                cursor += next;
                if (data[cursor + 3] >= 0xb9) { return cursor; }
                cursor += 3;
            }
            return -1;
        }

        public static int ReadPackLength(ReadOnlySpan<byte> pack)
        {
            if (TryReadPackLength(pack, out int length)) { return length; }
            throw new InvalidDataException("Truncated MPEG program stream pack header.");
        }

        public static bool TryReadPackLength(ReadOnlySpan<byte> pack, out int required)
        {
            required = 12;
            if (pack.Length < required) { return false; }
            if ((pack[4] & 0xf0) == 0x20) { return true; }
            if ((pack[4] & 0xc0) == 0x40)
            {
                required = 14;
                if (pack.Length < required) { return false; }
                required += pack[13] & 7;
                return required <= pack.Length;
            }
            throw new InvalidDataException("Invalid MPEG program stream pack header.");
        }
    }
}
