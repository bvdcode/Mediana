// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Documents.Compound;
using System.Buffers.Binary;

namespace Mediana.Documents.Word
{
    internal class BinaryWordData
    {
        private readonly byte[] _table;
        private readonly int _pairs;
        internal byte[] Word { get; }
        internal int MainCharacters { get; }
        internal int HeaderStart { get; }
        internal int HeaderCharacters { get; }
        internal int TextCharacters { get; }
        internal bool FacingPages => !Table(31).IsEmpty && (U16(Table(31).Span, 0) & 1) != 0;

        internal BinaryWordData(CompoundFile file, WordReaderOptions options, CancellationToken token)
        {
            Word = file.ReadStream("WordDocument", options.Package.MaximumPartBytes, token);
            ReadOnlySpan<byte> data = Word;
            if (U16(data, 0) != 0xa5ec) { throw new InvalidDataException("Invalid binary Word FIB identifier."); }
            int revision = U16(data, 2);
            if (revision < 0xc1) { throw new NotSupportedException("Binary Word requires the Word 97–2003 file format."); }
            int flags = U16(data, 10);
            if ((flags & 0x8100) != 0) { throw new NotSupportedException("The binary Word document is encrypted or obfuscated."); }
            if ((flags & 0x0002) != 0) { throw new NotSupportedException("Binary Word AutoText documents cannot be rendered as pages."); }
            int offset = checked(34 + U16(data, 32) * 2);
            int longs = U16(data, offset);
            if (longs < 11) { throw new InvalidDataException("Incomplete binary Word document length table."); }
            MainCharacters = I32(data, offset + 14);
            int footnotes = I32(data, offset + 18);
            HeaderCharacters = I32(data, offset + 22);
            long characters = (long)MainCharacters + footnotes + HeaderCharacters;
            if (MainCharacters < 0 || footnotes < 0 || HeaderCharacters < 0 || characters > options.MaximumCharacters)
            { throw new InvalidDataException("Binary Word exceeds MaximumCharacters or has an invalid text length."); }
            TextCharacters = (int)characters;
            HeaderStart = MainCharacters + footnotes;
            int pairCount = checked(offset + 2 + longs * 4);
            _pairs = pairCount + 2;
            int count = U16(data, pairCount);
            _ = Slice(data, _pairs, count * 8);
            if (count < 93) { throw new InvalidDataException("Incomplete binary Word FIB offset table."); }
            int additional = _pairs + count * 8;
            if (U16(data, additional) != 0) { revision = U16(data, additional + 2); }
            if (revision is not (0xc1 or 0xd9 or 0x101 or 0x10c or 0x112))
            { throw new NotSupportedException("Unsupported binary Word file revision."); }
            _table = file.ReadStream((flags & 0x0200) != 0 ? "1Table" : "0Table", options.Package.MaximumPartBytes, token);
        }

        internal ReadOnlyMemory<byte> Table(int index)
        {
            int length = I32(Word, _pairs + index * 8 + 4);
            if (length == 0) { return default; }
            int position = I32(Word, _pairs + index * 8);
            _ = Slice(_table, position, length);
            return _table.AsMemory(position, length);
        }

        internal ReadOnlyMemory<byte> AfterTable(int index)
        {
            ReadOnlyMemory<byte> data = Table(index);
            if (data.IsEmpty) { return default; }
            int position = I32(Word, _pairs + index * 8);
            return _table.AsMemory(position + data.Length);
        }

        internal static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> data, int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > data.Length - count)
            { throw new InvalidDataException("Binary Word structure exceeds its stream."); }
            return data.Slice(offset, count);
        }

        internal static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Slice(data, offset, 2));
        internal static short I16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt16LittleEndian(Slice(data, offset, 2));
        internal static int I32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(Slice(data, offset, 4));
    }
}
