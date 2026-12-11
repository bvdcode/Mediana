// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Audio
{
    internal static class AudioCrc16
    {
        public const int Polynomial = 0x8005;
        private const int CancellationIntervalBytes = 1024;
        private static readonly ushort[] Table = CreateTable();

        public static ushort Calculate(ReadOnlySpan<byte> data, ushort initial = 0, CancellationToken cancellationToken = default)
        {
            ushort crc = initial;
            ushort[] table = Table;
            while (!data.IsEmpty)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int length = Math.Min(data.Length, CancellationIntervalBytes);
                foreach (byte value in data[..length])
                {
                    crc = (ushort)((crc << 8) ^ table[(crc >> 8) ^ value]);
                }
                data = data[length..];
            }
            return crc;
        }

        private static ushort[] CreateTable()
        {
            ushort[] table = new ushort[256];
            for (int value = 0; value < table.Length; value++)
            {
                ushort crc = (ushort)(value << 8);
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (ushort)((crc << 1) ^ ((crc & 0x8000) != 0 ? Polynomial : 0));
                }
                table[value] = crc;
            }
            return table;
        }
    }
}
