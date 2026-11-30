// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Text;

namespace Mediana.Models.Mesh
{
    internal ref struct StepSyntax(ReadOnlySpan<byte> data, CancellationToken cancellationToken, int fileOffset = 0)
    {
        private const int MaximumNesting = 32;
        private readonly ReadOnlySpan<byte> _data = data;
        private int _position;
        internal readonly int Position => _position;

        internal bool End
        {
            get
            {
                SkipTrivia();
                return _position == _data.Length;
            }
        }

        internal byte Peek()
        {
            SkipTrivia();
            return _position < _data.Length ? _data[_position] : (byte)0;
        }

        internal bool Take(byte character)
        {
            if (Peek() != character) { return false; }
            _position++;
            return true;
        }

        internal void Require(byte character)
        {
            if (!Take(character)) { throw Error($"Expected '{(char)character}'."); }
        }

        internal void Require(ReadOnlySpan<byte> keyword)
        {
            SkipTrivia();
            if (!_data[_position..].StartsWith(keyword)) { throw Error("Unexpected section or exchange structure marker."); }
            _position += keyword.Length;
        }

        internal ReadOnlySpan<byte> Word()
        {
            SkipTrivia();
            int start = _position;
            if (_position < _data.Length && _data[_position] == '!') { _position++; }
            if (_position == _data.Length || !IsNameStart(_data[_position])) { throw Error("Expected an entity or section name."); }
            do { _position++; }
            while (_position < _data.Length && (IsNameStart(_data[_position]) || IsDigit(_data[_position])));
            return _data[start.._position];
        }

        internal ReadOnlySpan<byte> String()
        {
            Require((byte)'\'');
            int start = _position;
            while (_position < _data.Length)
            {
                int end = _data[_position..].IndexOf((byte)'\'');
                if (end < 0) { break; }
                _position += end + 1;
                if (_position >= _data.Length || _data[_position] != '\'') { return _data[start..(_position - 1)]; }
                _position++;
            }
            throw Error("Unterminated string.");
        }

        internal ReadOnlySpan<byte> Enumeration()
        {
            Require((byte)'.');
            int start = _position;
            ReadOnlySpan<byte> name = Word();
            if (name.Length != _position - start || _position == _data.Length || _data[_position++] != '.')
            {
                throw Error("Invalid enumeration.");
            }
            return name;
        }

        internal bool Logical()
        {
            ReadOnlySpan<byte> value = Enumeration();
            if (value.SequenceEqual("T"u8)) { return true; }
            if (value.SequenceEqual("F"u8)) { return false; }
            throw Error("Expected .T. or .F.");
        }

        internal int Reference()
        {
            Require((byte)'#');
            if (_position == _data.Length || !IsDigit(_data[_position])) { throw Error("Expected an entity instance identifier."); }
            return PositiveInteger();
        }

        internal List<int> References(int maximum = int.MaxValue)
        {
            List<int> result = [];
            Require((byte)'(');
            if (Take((byte)')')) { return result; }
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (result.Count == maximum) { throw new NotSupportedException("STEP reference list exceeds its preview limit."); }
                result.Add(Reference());
            }
            while (Take((byte)','));
            Require((byte)')');
            return result;
        }

        internal (double X, double Y, double Z) Triple()
        {
            Require((byte)'(');
            double x = Real();
            Require((byte)',');
            double y = Real();
            Require((byte)',');
            double z = Real();
            Require((byte)')');
            return (x, y, z);
        }

        internal int PositiveInteger()
        {
            int value = Integer();
            return value > 0 ? value : throw Error("Expected a positive integer.");
        }

        internal int Integer()
        {
            ReadOnlySpan<byte> number = Number();
            if (!Utf8Parser.TryParse(number, out int value, out int length) || length != number.Length)
            {
                throw Error("Expected a 32-bit integer.");
            }
            return value;
        }

        internal double Real()
        {
            ReadOnlySpan<byte> number = Number();
            if (!Utf8Parser.TryParse(number, out double value, out int length) || length != number.Length || !double.IsFinite(value))
            {
                throw Error("Expected a finite real value.");
            }
            return value;
        }

        private ReadOnlySpan<byte> Number()
        {
            SkipTrivia();
            int start = _position;
            if (_position < _data.Length && _data[_position] is (byte)'+' or (byte)'-') { _position++; }
            int digits = Digits();
            bool real = _position < _data.Length && _data[_position] == '.';
            if (real)
            {
                _position++;
                digits += Digits();
            }
            if (digits == 0) { throw Error("Expected a number."); }
            if (_position < _data.Length && _data[_position] == 'E')
            {
                if (!real) { throw Error("A STEP real exponent requires a decimal point."); }
                _position++;
                if (_position < _data.Length && _data[_position] is (byte)'+' or (byte)'-') { _position++; }
                if (Digits() == 0) { throw Error("Expected exponent digits."); }
            }
            return _data[start.._position];
        }

        private int Digits()
        {
            int start = _position;
            while (_position < _data.Length && IsDigit(_data[_position])) { _position++; }
            return _position - start;
        }

        internal void SkipList(int depth = 0)
        {
            if (depth >= MaximumNesting) { throw Error("Parameter nesting exceeds the STEP limit."); }
            Require((byte)'(');
            if (Take((byte)')')) { return; }
            do { SkipValue(depth + 1); }
            while (Take((byte)','));
            Require((byte)')');
        }

        internal void SkipValue(int depth = 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte value = Peek();
            switch (value)
            {
                case (byte)'(':
                    SkipList(depth);
                    return;
                case (byte)'\'':
                    String();
                    return;
                case (byte)'"':
                    SkipBinary();
                    return;
                case (byte)'#':
                    Reference();
                    return;
                case (byte)'$':
                case (byte)'*':
                    _position++;
                    return;
                case (byte)'.' when _position + 1 < _data.Length && IsNameStart(_data[_position + 1]):
                    Enumeration();
                    return;
                case (byte)'.':
                case (byte)'+':
                case (byte)'-':
                case >= (byte)'0' and <= (byte)'9':
                    Number();
                    return;
                default:
                    Word();
                    SkipList(depth);
                    return;
            }
        }

        private void SkipBinary()
        {
            Require((byte)'"');
            if (_position == _data.Length || _data[_position++] is < (byte)'0' or > (byte)'3')
            {
                throw Error("Invalid binary literal.");
            }
            while (_position < _data.Length && (IsDigit(_data[_position]) || _data[_position] is >= (byte)'A' and <= (byte)'F'))
            {
                _position++;
            }
            if (_position == _data.Length || _data[_position++] != '"') { throw Error("Invalid binary literal."); }
        }

        private void SkipTrivia()
        {
            while (_position < _data.Length)
            {
                if (_data[_position] is (byte)' ' or (byte)'\t' or (byte)'\n' or (byte)'\r')
                {
                    _position++;
                    continue;
                }
                if (!_data[_position..].StartsWith("/*"u8)) { return; }
                int end = _data[(_position + 2)..].IndexOf("*/"u8);
                if (end < 0) { throw Error("Unterminated comment."); }
                _position += end + 4;
            }
        }

        private static bool IsNameStart(byte c) => c == '_' || c is >= (byte)'A' and <= (byte)'Z';
        private static bool IsDigit(byte c) => c is >= (byte)'0' and <= (byte)'9';

        internal readonly InvalidDataException Error(string message) => new($"Invalid STEP Part 21 at byte {fileOffset + _position}. {message}");
    }
}
