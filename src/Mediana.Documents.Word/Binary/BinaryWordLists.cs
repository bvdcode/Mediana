// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using static Mediana.Documents.Word.BinaryWordData;

namespace Mediana.Documents.Word
{
    internal class BinaryWordLists(BinaryWordData data, CancellationToken token)
    {
        private (BinaryWordListLevel[] Levels, int?[] Counters)[]? _lists;

        internal BinaryWordListLevel? AddPrefix(List<WordInline> result, short index, int level, WordRunFormat run, BinaryWordStyles styles)
        {
            if (index is 0 or -2047) { return null; }
            int item = Math.Abs((int)index);
            _lists ??= Read();
            if (item > _lists.Length || item > 2046) { throw new InvalidDataException("Missing binary Word list instance."); }
            (BinaryWordListLevel[] levels, int?[] counters) = _lists[item - 1];
            if ((uint)level >= levels.Length) { throw new InvalidDataException("Missing binary Word list level."); }
            BinaryWordListLevel rule = levels[level];
            counters[level] = counters[level] is int prior ? checked(prior + 1) : rule.Start;
            for (int child = level + 1; child < levels.Length; child++)
            {
                if (level < levels[child].RestartAfter) { counters[child] = null; }
            }
            if (rule.NumberFormat == 0xff) { return rule; }
            WordRunFormat labelStyle = styles.Character(run, rule.Character.Span);
            string label = rule.NumberFormat == 0x17 ? Bullet(rule.Pattern, ref labelStyle) : Label(rule, levels, counters);
            if (label.Length != 0) { result.Add(new WordText(label, labelStyle)); }
            switch (rule.Follow)
            {
                case 0: result.Add(new WordTab(run)); break;
                case 1: result.Add(new WordText(" ", run)); break;
                case 2: break;
                default: throw new InvalidDataException("Invalid binary Word list suffix.");
            }
            return rule;
        }

        private (BinaryWordListLevel[] Levels, int?[] Counters)[] Read()
        {
            const int ListHeaderLength = 28, InstanceHeaderLength = 16;
            ReadOnlySpan<byte> headers = data.Table(73).Span;
            int count = I16(headers, 0);
            if (count < 0 || headers.Length != 2 + count * ListHeaderLength)
            { throw new InvalidDataException("Invalid binary Word list table length."); }
            Dictionary<int, BinaryWordListLevel[]> definitions = [];
            ReadOnlyMemory<byte> levels = data.AfterTable(73);
            int position = 0;
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlySpan<byte> header = headers.Slice(2 + i * ListHeaderLength, ListHeaderLength);
                BinaryWordListLevel[] group = new BinaryWordListLevel[(header[26] & 1) != 0 ? 1 : 9];
                for (int level = 0; level < group.Length; level++) { group[level] = ReadLevel(levels, level, ref position); }
                if (!definitions.TryAdd(I32(header, 0), group)) { throw new InvalidDataException("Duplicate binary Word list id."); }
            }

            ReadOnlyMemory<byte> instances = data.Table(74);
            ReadOnlySpan<byte> bytes = instances.Span;
            int total = I32(bytes, 0);
            if (total is < 0 or > 2046 || total > (bytes.Length - 4) / InstanceHeaderLength)
            { throw new InvalidDataException("Invalid binary Word list instance count."); }
            (BinaryWordListLevel[] Levels, int?[] Counters)[] result = new (BinaryWordListLevel[], int?[])[total];
            position = 4 + total * InstanceHeaderLength;
            for (int i = 0; i < total; i++)
            {
                token.ThrowIfCancellationRequested();
                int header = 4 + i * InstanceHeaderLength;
                if (!definitions.TryGetValue(I32(bytes, header), out BinaryWordListLevel[]? original))
                { throw new InvalidDataException("Missing binary Word list definition."); }
                int overrides = bytes[header + 12];
                if (overrides > original.Length) { throw new InvalidDataException("Invalid binary Word list override count."); }
                BinaryWordListLevel[] instance = overrides == 0 ? original : (BinaryWordListLevel[])original.Clone();
                _ = Slice(bytes, position, 4);
                position += 4;
                for (int j = 0; j < overrides; j++)
                {
                    int start = I32(bytes, position), flags = Slice(bytes, position + 4, 4)[0];
                    int level = flags & 15;
                    if (level >= instance.Length) { throw new InvalidDataException("Invalid binary Word list override level."); }
                    position += 8;
                    if ((flags & 0x20) != 0)
                    {
                        BinaryWordListLevel altered = ReadLevel(instances, level, ref position);
                        instance[level] = altered with { Start = (flags & 0x10) != 0 ? altered.Start : original[level].Start };
                    }
                    else if ((flags & 0x10) != 0) { instance[level] = instance[level] with { Start = start }; }
                }
                result[i] = (instance, new int?[instance.Length]);
            }
            return result;
        }

        private static BinaryWordListLevel ReadLevel(ReadOnlyMemory<byte> bytes, int level, ref int position)
        {
            ReadOnlySpan<byte> raw = Slice(bytes.Span, position, 28);
            ushort[] offsets = new ushort[9];
            for (int i = 0; i < offsets.Length; i++) { offsets[i] = raw[6 + i]; }
            int cursor = position + 28;
            _ = Slice(bytes.Span, cursor, raw[24] + raw[25]);
            ReadOnlyMemory<byte> paragraph = bytes.Slice(cursor, raw[25]), character = bytes.Slice(cursor + raw[25], raw[24]);
            cursor += raw[24] + raw[25];
            int length = U16(bytes.Span, cursor) * 2;
            string pattern = BinaryWordText.DecodeUnicode(Slice(bytes.Span, cursor + 2, length));
            position = cursor + 2 + length;
            return new(I32(raw, 0), raw[4], raw[15], (raw[5] & 8) == 0 ? level : raw[26], (raw[5] & 4) != 0,
                pattern, offsets, paragraph, character);
        }

        private static string Label(BinaryWordListLevel rule, BinaryWordListLevel[] levels, int?[] counters)
        {
            StringBuilder text = new();
            for (int i = 0; i < rule.Pattern.Length; i++)
            {
                char value = rule.Pattern[i];
                if (value >= levels.Length || rule.Positions[value] != i + 1) { text.Append(value); continue; }
                BinaryWordListLevel referenced = levels[value];
                int number = counters[value] ?? referenced.Start;
                string format = (rule.Legal && referenced.NumberFormat != 0x16 ? 0 : referenced.NumberFormat) switch
                {
                    0 => "decimal",
                    1 => "upperRoman",
                    2 => "lowerRoman",
                    3 => "upperLetter",
                    4 => "lowerLetter",
                    0x16 => "decimalZero",
                    _ => throw new NotSupportedException("Unsupported binary Word numbering format: " + referenced.NumberFormat)
                };
                text.Append(WordNumbering.Format(number, format));
            }
            return text.ToString();
        }

        private static string Bullet(string original, ref WordRunFormat style)
        {
            if (string.Equals(style.Family, "Symbol", StringComparison.OrdinalIgnoreCase))
            {
                if (original is "\uf0b7" or "\u00b7") { style = style with { Family = "Noto Sans Symbols 2" }; return "\u2022"; }
                if (original is "\uf0a7" or "\u00a7") { style = style with { Family = "Noto Sans Symbols 2" }; return "\u2663"; }
            }
            return original;
        }
    }
}
