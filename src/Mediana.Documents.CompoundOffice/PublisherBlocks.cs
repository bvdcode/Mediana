// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Documents.CompoundOffice
{
    internal static class PublisherBlocks
    {
        internal static int I32(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(Span(bytes, offset, 4));

        internal static int U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Span(bytes, offset, 2));

        internal static ReadOnlySpan<byte> Span(ReadOnlySpan<byte> bytes, int offset, int length)
        {
            if (offset < 0 || length < 0 || offset > bytes.Length - length)
            { throw new InvalidDataException("Publisher structure exceeds its stream bounds."); }
            return bytes.Slice(offset, length);
        }

        internal static ReadOnlyMemory<byte> Chunk(ReadOnlyMemory<byte> bytes, int offset)
        {
            int length = I32(bytes.Span, offset);
            _ = Span(bytes.Span, offset, length);
            if (length < 4) { throw new InvalidDataException("Invalid Publisher chunk length."); }
            return bytes.Slice(offset + 4, length - 4);
        }

        internal static IEnumerable<PublisherBlock> Read(ReadOnlyMemory<byte> bytes, CancellationToken token)
        {
            for (int offset = 0; offset < bytes.Length;)
            {
                token.ThrowIfCancellationRequested();
                int header = U16(bytes.Span, offset);
                byte id = (byte)header, type = (byte)(header >> 8);
                offset += 2;
                int size = type switch
                {
                    0x05 or 0x08 or 0x0a or 0x78 => 0,
                    0x07 or 0x10 or 0x12 or 0x18 or 0x1a => 2,
                    0x20 or 0x22 or 0x58 or 0x68 or 0x70 or 0xb8 => 4,
                    0x28 => 8,
                    0x38 => 16,
                    0x48 => 24,
                    0x80 or 0x82 or 0x88 or 0x8a or 0x90 or 0x98 or 0xa0 or 0xc0 => -1,
                    _ => throw new NotSupportedException($"Unsupported Publisher block type 0x{type:X2}.")
                };
                ReadOnlyMemory<byte> field;
                if (size < 0)
                {
                    field = Chunk(bytes, offset);
                    offset += 4 + field.Length;
                }
                else
                {
                    _ = Span(bytes.Span, offset, size);
                    field = bytes.Slice(offset, size);
                    offset += size;
                }
                yield return new(id, type, field);
            }
        }

        internal static double Points(int emus) => emus / 12_700d;
    }
}
