// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Images.Xcf
{
    internal ref struct XcfReader(ReadOnlySpan<byte> bytes)
    {
        private ReadOnlySpan<byte> remaining = bytes;

        public int Remaining => remaining.Length;
        public uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));
        public int ReadInt32() => BinaryPrimitives.ReadInt32BigEndian(Take(4));
        public float ReadSingle() => BinaryPrimitives.ReadSingleBigEndian(Take(4));

        public int ReadDimension()
        {
            uint dimension = ReadUInt32();
            return dimension is > 0 and <= int.MaxValue
                ? (int)dimension : throw new InvalidDataException("Invalid XCF image, layer or mask dimension.");
        }

        public ulong ReadPointer(int size) => ReadPointer(Take(size));

        public static ulong ReadPointer(ReadOnlySpan<byte> bytes)
            => bytes.Length == 4 ? BinaryPrimitives.ReadUInt32BigEndian(bytes) : BinaryPrimitives.ReadUInt64BigEndian(bytes);

        public bool ReadProperty(out uint property, out ReadOnlySpan<byte> payload)
        {
            property = ReadUInt32();
            payload = TakeBlock();
            if (property == 0 && !payload.IsEmpty) { throw new InvalidDataException("Invalid XCF property terminator."); }
            return property != 0;
        }

        public ReadOnlySpan<byte> ReadString()
        {
            ReadOnlySpan<byte> payload = TakeBlock();
            if (payload.IsEmpty) { return payload; }
            if (payload[^1] != 0) { throw new InvalidDataException("Unterminated XCF string."); }
            return payload[..^1];
        }

        public ReadOnlySpan<byte> TakeBlock()
        {
            uint length = ReadUInt32();
            if (length > remaining.Length) { throw new InvalidDataException("Truncated XCF block."); }
            return Take((int)length);
        }

        public ReadOnlySpan<byte> Take(int count)
        {
            if ((uint)count > remaining.Length) { throw new InvalidDataException("Truncated XCF structure."); }
            ReadOnlySpan<byte> result = remaining[..count];
            remaining = remaining[count..];
            return result;
        }

        public static int Offset(ulong pointer, int minimum, int fileLength)
            => pointer >= (ulong)minimum && pointer < (ulong)fileLength
                ? (int)pointer : throw new InvalidDataException("Invalid XCF file offset.");
    }
}
