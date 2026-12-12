// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Formats.Riff
{
    internal readonly record struct BitmapInfoHeader(int DeclaredSize, int Width, int Height, ushort Planes, uint Compression)
    {
        internal const int Size = 40;
        private const int CompressionOffset = 16;

        internal static uint? ReadCompression(ReadOnlySpan<byte> data) => data.Length >= CompressionOffset + sizeof(uint)
            ? BinaryPrimitives.ReadUInt32LittleEndian(data[CompressionOffset..]) : null;

        internal static bool TryRead(ReadOnlySpan<byte> data, out BitmapInfoHeader header)
        {
            header = default;
            if (data.Length < Size)
            {
                return false;
            }
            uint declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(data);
            if (declaredSize < Size || declaredSize > data.Length)
            {
                return false;
            }
            header = new((int)declaredSize, BinaryPrimitives.ReadInt32LittleEndian(data[4..]),
                BinaryPrimitives.ReadInt32LittleEndian(data[8..]), BinaryPrimitives.ReadUInt16LittleEndian(data[12..]),
                BinaryPrimitives.ReadUInt32LittleEndian(data[CompressionOffset..]));
            return true;
        }
    }
}
