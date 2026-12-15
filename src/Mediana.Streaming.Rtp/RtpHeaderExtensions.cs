// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal static class RtpHeaderExtensions
    {
        internal const ushort OneByte = 0xbede;
        internal const ushort TwoBytes = 0x1000;

        internal static bool TryLocate(ushort profile, ReadOnlySpan<byte> data, byte id, out int offset, out int length)
        {
            offset = 0;
            length = 0;
            bool compact = profile == OneByte;
            if (id == 0 || (!compact && (profile & 0xfff0) != TwoBytes))
            {
                return false;
            }
            while (offset < data.Length)
            {
                byte header = data[offset++];
                if (header == 0)
                {
                    continue;
                }
                int current;
                if (compact)
                {
                    current = header >> 4;
                    if (current is 0 or 15)
                    {
                        return false;
                    }
                    length = (header & 15) + 1;
                }
                else
                {
                    current = header;
                    if (offset == data.Length)
                    {
                        return false;
                    }
                    length = data[offset++];
                }
                if (length > data.Length - offset)
                {
                    return false;
                }
                if (current == id)
                {
                    return true;
                }
                offset += length;
            }
            return false;
        }
    }
}
