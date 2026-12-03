// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal ref struct RtfLexer(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _index;

        internal RtfToken Next()
        {
            while (_index < _data.Length && _data[_index] is 10 or 13) { _index++; }
            if (_index == _data.Length) { return new(RtfTokenKind.End); }
            int start = _index;
            byte first = _data[_index++];
            switch (first)
            {
                case (byte)'{': return new(RtfTokenKind.Open);
                case (byte)'}': return new(RtfTokenKind.Close);
                case (byte)'\\': return Escape();
                default:
                    while (_index < _data.Length && _data[_index] is not (10 or 13 or (byte)'{' or (byte)'}' or (byte)'\\'))
                    { _index++; }
                    return new(RtfTokenKind.Text, _data[start.._index]);
            }
        }

        internal ReadOnlySpan<byte> Take(int length)
        {
            if (length < 0 || length > _data.Length - _index) { throw new InvalidDataException("Truncated RTF control sequence."); }
            ReadOnlySpan<byte> value = _data.Slice(_index, length);
            _index += length;
            return value;
        }

        private RtfToken Escape()
        {
            int start = _index;
            byte first = Take(1)[0];
            if (first == (byte)'\'')
            {
                ReadOnlySpan<byte> pair = Take(2);
                return new(RtfTokenKind.Hex, value: Hex(pair[0]) * 16 + Hex(pair[1]));
            }
            if (!Letter(first)) { return new(RtfTokenKind.Symbol, value: first); }
            while (_index < _data.Length && Letter(_data[_index])) { _index++; }
            ReadOnlySpan<byte> name = _data[start.._index];
            if (name.Length > 32) { throw new InvalidDataException("RTF control word exceeds 32 characters."); }
            bool negative = _index + 1 < _data.Length && _data[_index] == (byte)'-' && Digit(_data[_index + 1]);
            if (negative) { _index++; }
            int digits = _index;
            long number = 0;
            while (_index < _data.Length && Digit(_data[_index]))
            {
                number = number * 10 + _data[_index++] - '0';
                if (number > (long)int.MaxValue + (negative ? 1 : 0))
                { throw new InvalidDataException("RTF numeric argument is outside its range."); }
            }
            int? value = digits == _index ? null : (int)(negative ? -number : number);
            if (_index < _data.Length && _data[_index] == (byte)' ') { _index++; }
            return new(RtfTokenKind.Control, name, value);
        }

        private static bool Letter(byte value) => value is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';
        private static bool Digit(byte value) => value is >= (byte)'0' and <= (byte)'9';
        internal static int Hex(byte value) => value switch
        {
            >= (byte)'0' and <= (byte)'9' => value - '0',
            >= (byte)'a' and <= (byte)'f' => value - 'a' + 10,
            >= (byte)'A' and <= (byte)'F' => value - 'A' + 10,
            _ => throw new InvalidDataException("Invalid hexadecimal RTF escape.")
        };
    }
}
