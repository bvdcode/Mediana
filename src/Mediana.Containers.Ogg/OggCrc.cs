// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Containers.Ogg
{
    internal static class OggCrc
    {
        private const int ByteValues = 256;
        private const int WordBytes = sizeof(ulong);
        private const uint Polynomial = 0x04c11db7;
        private static readonly uint[] Table = CreateTable();

        public static uint Compute(ReadOnlySpan<byte> page)
        {
            uint crc = Append(0, page[..OggPage.ChecksumOffset]);
            for (int index = 0; index < sizeof(uint); index++)
            {
                crc = (crc << 8) ^ Table[crc >> 24];
            }
            return Append(crc, page[(OggPage.ChecksumOffset + sizeof(uint))..]);
        }

        private static uint Append(uint crc, ReadOnlySpan<byte> bytes)
        {
            uint[] table = Table;
            int offset = 0;
            for (; offset <= bytes.Length - WordBytes; offset += WordBytes)
            {
                ulong word = BinaryPrimitives.ReadUInt64BigEndian(bytes[offset..]) ^ ((ulong)crc << 32);
                crc = table[7 * ByteValues + (byte)(word >> 56)]
                    ^ table[6 * ByteValues + (byte)(word >> 48)]
                    ^ table[5 * ByteValues + (byte)(word >> 40)]
                    ^ table[4 * ByteValues + (byte)(word >> 32)]
                    ^ table[3 * ByteValues + (byte)(word >> 24)]
                    ^ table[2 * ByteValues + (byte)(word >> 16)]
                    ^ table[ByteValues + (byte)(word >> 8)]
                    ^ table[(byte)word];
            }
            foreach (byte value in bytes[offset..])
            {
                crc = (crc << 8) ^ table[(byte)(crc >> 24) ^ value];
            }
            return crc;
        }

        private static uint[] CreateTable()
        {
            uint[] table = new uint[WordBytes * ByteValues];
            for (uint index = 0; index < ByteValues; index++)
            {
                uint crc = index << 24;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ Polynomial : crc << 1;
                }
                table[index] = crc;
            }
            for (int offset = ByteValues; offset < table.Length; offset++)
            {
                uint crc = table[offset - ByteValues];
                table[offset] = (crc << 8) ^ table[crc >> 24];
            }
            return table;
        }
    }
}
