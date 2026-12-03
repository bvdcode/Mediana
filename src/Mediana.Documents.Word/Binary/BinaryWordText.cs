// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;

namespace Mediana.Documents.Word
{
    internal class BinaryWordText
    {
        private static readonly Encoding Unicode = new UnicodeEncoding(false, false, true);
        private static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        internal string Text { get; }
        internal IReadOnlyList<BinaryWordPiece> Pieces { get; }

        internal BinaryWordText(BinaryWordData data, CancellationToken token)
        {
            ReadOnlyMemory<byte> clx = data.Table(33);
            ReadOnlySpan<byte> bytes = clx.Span;
            List<ReadOnlyMemory<byte>> properties = [];
            List<BinaryWordPiece> pieces = [];
            int cursor = 0;
            while (cursor < bytes.Length && bytes[cursor] == 1)
            {
                token.ThrowIfCancellationRequested();
                int length = BinaryWordData.U16(bytes, cursor + 1);
                cursor += 3;
                _ = BinaryWordData.Slice(bytes, cursor, length);
                properties.Add(clx.Slice(cursor, length));
                cursor += length;
            }
            if (cursor >= bytes.Length || bytes[cursor] != 2) { throw new InvalidDataException("Binary Word piece table is missing."); }
            int size = BinaryWordData.I32(bytes, cursor + 1);
            ReadOnlySpan<byte> table = BinaryWordData.Slice(bytes, cursor + 5, size);
            if (size < 4 || (size - 4) % 12 != 0) { throw new InvalidDataException("Invalid binary Word piece table length."); }
            int count = (size - 4) / 12, first = BinaryWordData.I32(table, 0);
            if (first != 0) { throw new InvalidDataException("The binary Word piece table starts outside CP zero."); }
            StringBuilder result = new(data.TextCharacters);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                int end = BinaryWordData.I32(table, (i + 1) * 4);
                if (end < first) { throw new InvalidDataException("Unordered binary Word piece table."); }
                if (first >= data.TextCharacters) { break; }
                int pcd = (count + 1) * 4 + 8 * i;
                int packed = BinaryWordData.I32(table, pcd + 2);
                if (packed < 0) { throw new InvalidDataException("Invalid binary Word piece address."); }
                bool compressed = (packed & 0x40000000) != 0;
                int offset = compressed ? (packed & 0x3fffffff) / 2 : packed;
                int characterBytes = compressed ? 1 : 2;
                int stop = Math.Min(end, data.TextCharacters);
                if (stop > first)
                {
                    ReadOnlySpan<byte> source = BinaryWordData.Slice(data.Word, offset, checked((stop - first) * characterBytes));
                    if (compressed) { result.Append(Western.GetString(source)); }
                    else
                    {
                        for (int j = 0; j < source.Length; j += 2) { result.Append((char)BinaryWordData.U16(source, j)); }
                    }
                    int prm = BinaryWordData.U16(table, pcd + 6);
                    ReadOnlyMemory<byte> modifiers = default;
                    if ((prm & 1) != 0)
                    {
                        int index = prm >> 1;
                        if (index >= properties.Count) { throw new InvalidDataException("Invalid binary Word piece formatting index."); }
                        modifiers = properties[index];
                    }
                    else if (prm != 0) { throw new NotSupportedException("Compact piece formatting is not supported in binary Word."); }
                    pieces.Add(new(first, stop, offset, characterBytes, modifiers));
                }
                first = end;
            }
            if (result.Length != data.TextCharacters) { throw new InvalidDataException("Binary Word pieces do not cover the document text."); }
            Text = result.ToString();
            Pieces = pieces.AsReadOnly();
        }

        internal BinaryWordPiece Piece(int cp)
        {
            int min = 0, max = Pieces.Count - 1;
            while (min <= max)
            {
                int mid = min + (max - min) / 2;
                BinaryWordPiece piece = Pieces[mid];
                if (cp < piece.Start) { max = mid - 1; }
                else if (cp >= piece.End) { min = mid + 1; }
                else { return piece; }
            }
            throw new InvalidDataException("Binary Word text position has no piece.");
        }

        internal static string DecodeUnicode(ReadOnlySpan<byte> data) => Unicode.GetString(data);
    }
}
