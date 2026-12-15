// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    internal class EbmlOutput(MediaBufferBuilder output)
    {
        internal const int MasterSizeWidth = 8;
        private const int InitialCapacity = 512;

        internal int Position => output.Length;

        public int BeginMaster(uint id)
        {
            WriteId(id);
            int offset = output.Length;
            WriteSize(output.Append(MasterSizeWidth, InitialCapacity), 0);
            return offset;
        }

        public int BeginOpenMaster(uint id)
        {
            WriteId(id);
            int offset = output.Length;
            BinaryPrimitives.WriteUInt64BigEndian(output.Append(MasterSizeWidth, InitialCapacity), (1UL << 57) - 1);
            return offset;
        }

        public void EndMaster(int offset)
            => WriteSize(output.Written.Slice(offset, MasterSizeWidth), (ulong)(Position - offset - MasterSizeWidth));

        public void WriteElementHeader(uint id, ulong size)
        {
            WriteId(id);
            WriteSize(output.Append(SizeWidth(size), InitialCapacity), size);
        }

        public void WriteUnsigned(uint id, ulong value)
        {
            int width = UnsignedWidth(value);
            WriteElementHeader(id, (ulong)width);
            WriteInteger(output.Append(width, InitialCapacity), value);
        }

        public int ReserveWord(uint id)
        {
            WriteElementHeader(id, sizeof(ulong));
            int offset = Position;
            output.Append(sizeof(ulong), InitialCapacity).Clear();
            return offset;
        }

        public void PatchWord(int offset, ulong value) => BinaryPrimitives.WriteUInt64BigEndian(output.Written[offset..], value);

        public void WriteText(uint id, string value)
        {
            int length = Encoding.UTF8.GetByteCount(value);
            WriteElementHeader(id, (ulong)length);
            Encoding.UTF8.GetBytes(value, output.Append(length, InitialCapacity));
        }

        public void WriteBinary(uint id, ReadOnlySpan<byte> bytes)
        {
            WriteElementHeader(id, (ulong)bytes.Length);
            WritePayload(bytes);
        }

        public void WritePayload(ReadOnlySpan<byte> bytes) => bytes.CopyTo(output.Append(bytes.Length, InitialCapacity));

        public static int ElementHeaderWidth(uint id, ulong size) => UnsignedWidth(id) + SizeWidth(size);

        public static int UnsignedElementWidth(uint id, ulong value)
        {
            int width = UnsignedWidth(value);
            return ElementHeaderWidth(id, (ulong)width) + width;
        }

        public static void WriteSize(Span<byte> bytes, ulong size)
        {
            ulong marker = 1UL << (7 * bytes.Length);
            if (size >= marker - 1)
            {
                throw new NotSupportedException("The EBML size exceeds the selected variable integer width.");
            }
            WriteInteger(bytes, marker | size);
        }

        private void WriteId(uint id) => WriteInteger(output.Append(UnsignedWidth(id), InitialCapacity), id);

        internal static int SizeWidth(ulong value)
        {
            if (value >= (1UL << 56) - 1)
            {
                throw new NotSupportedException("The EBML size exceeds the maximum finite size.");
            }
            return (BitOperations.Log2(value + 1) / 7) + 1;
        }

        private static int UnsignedWidth(ulong value) => (BitOperations.Log2(value) / 8) + 1;

        private static void WriteInteger(Span<byte> bytes, ulong value)
        {
            for (int position = bytes.Length - 1; position >= 0; position--)
            {
                bytes[position] = unchecked((byte)value);
                value >>= 8;
            }
        }
    }
}
