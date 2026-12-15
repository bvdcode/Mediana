// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Formats.Video
{
    internal static class Av1ObuSize
    {
        internal const int MaximumBytes = 8;

        internal static int Width(int value) => BitOperations.Log2((uint)value) / 7 + 1;

        internal static int Write(Span<byte> destination, int value)
        {
            int offset = 0;
            while (value >= 128)
            {
                destination[offset++] = (byte)((value & 127) | 128);
                value >>= 7;
            }
            destination[offset] = (byte)value;
            return offset + 1;
        }

        internal static bool TryReadLength(ref ReadOnlySpan<byte> input, out int length)
        {
            ulong value = 0;
            int limit = Math.Min(input.Length, MaximumBytes);
            for (int index = 0; index < limit; index++)
            {
                byte next = input[index];
                value |= (ulong)(next & 127) << (index * 7);
                if ((next & 128) == 0 && value <= int.MaxValue)
                {
                    length = (int)value;
                    input = input[(index + 1)..];
                    return true;
                }
                if ((next & 128) == 0) { break; }
            }
            length = 0;
            return false;
        }

        internal static int WriteSizedObu(ReadOnlySpan<byte> obu, ReadOnlySpan<byte> payload, Span<byte> destination)
        {
            byte header = obu[0];
            if ((header & 2) != 0)
            {
                obu.CopyTo(destination);
                return obu.Length;
            }
            int headerBytes = (header & 4) == 0 ? 1 : 2;
            byte extension = headerBytes == 2 ? obu[1] : (byte)0;
            int prefixBytes = headerBytes + Width(payload.Length);
            // Move the payload first when the new size field overlaps the source.
            payload.CopyTo(destination[prefixBytes..]);
            destination[0] = (byte)(header | 2);
            if (headerBytes == 2)
            {
                destination[1] = extension;
            }
            Write(destination[headerBytes..], payload.Length);
            return prefixBytes + payload.Length;
        }
    }
}
