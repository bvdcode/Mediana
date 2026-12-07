// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Av1
{
    internal static class Av1ObuFraming
    {
        internal const int MaximumLengthBytes = 8;
        internal const int MaximumHeaderBytes = 2 + MaximumLengthBytes;

        internal static bool HasOpeningSequence(ReadOnlySpan<byte> prefix)
        {
            if (!TryReadSizedHeader(prefix, out int type, out int bytes) || type != 2)
            {
                return false;
            }
            prefix = prefix[bytes..];
            while (TryReadSizedHeader(prefix, out type, out bytes) && bytes <= prefix.Length)
            {
                if (type == 1)
                {
                    ReadOnlySpan<byte> obu = prefix[..bytes];
                    int headerBytes = (obu[0] & 4) != 0 ? 2 : 1;
                    ReadOnlySpan<byte> payload = obu[headerBytes..];
                    return TryReadLength(ref payload, out int length) && length != 0 && payload[0] >> 5 <= 2;
                }
                if (type is 2 or 3 or 4 or 6 or 7 or 8) { return false; }
                prefix = prefix[bytes..];
            }
            return false;
        }

        internal static bool TryReadSizedHeader(ReadOnlySpan<byte> prefix, out int type, out int obuBytes)
        {
            type = 0;
            obuBytes = 0;
            if (prefix.IsEmpty || (prefix[0] & 0x83) != 2) { return false; }
            byte header = prefix[0];
            int headerBytes = (header & 4) != 0 ? 2 : 1;
            if (prefix.Length < headerBytes || (headerBytes == 2 && (prefix[1] & 7) != 0)) { return false; }
            ReadOnlySpan<byte> payload = prefix[headerBytes..];
            if (!TryReadLength(ref payload, out int length) || length > Array.MaxLength - (prefix.Length - payload.Length))
            {
                return false;
            }
            type = (header >> 3) & 15;
            if (type == 2 && length != 0) { return false; }
            obuBytes = prefix.Length - payload.Length + length;
            return true;
        }

        internal static bool TryReadLength(ref ReadOnlySpan<byte> input, out int length)
        {
            ulong value = 0;
            int limit = Math.Min(input.Length, MaximumLengthBytes);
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
    }
}
