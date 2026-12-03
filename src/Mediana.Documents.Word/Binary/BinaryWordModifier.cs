// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Word
{
    internal ref struct BinaryWordModifier(ReadOnlySpan<byte> remaining)
    {
        private ReadOnlySpan<byte> _remaining = remaining;
        internal int Code { get; private set; }
        internal ReadOnlySpan<byte> Value { get; private set; }
        internal int Byte => Value[0];
        internal int Integer => BinaryWordData.I32(Value, 0);
        internal int Signed => BinaryWordData.I16(Value, 0);
        internal int Unsigned => BinaryWordData.U16(Value, 0);

        internal bool MoveNext()
        {
            if (_remaining.IsEmpty) { return false; }
            Code = BinaryWordData.U16(_remaining, 0);
            _remaining = _remaining[2..];
            int type = Code >> 13;
            int header = type != 6 ? 0 : Code == 0xd608 ? 2 : 1;
            int length = type switch
            {
                0 or 1 => 1,
                2 or 4 or 5 => 2,
                3 => 4,
                6 when header == 2 => BinaryWordData.U16(_remaining, 0) - 1,
                6 => VariableLength(),
                7 => 3,
                _ => throw new InvalidDataException("Invalid binary Word property type.")
            };
            Value = BinaryWordData.Slice(_remaining, header, length);
            _remaining = _remaining[(header + length)..];
            return true;
        }

        private int VariableLength()
        {
            int length = BinaryWordData.Slice(_remaining, 0, 1)[0];
            if (Code != 0xc615 || length != 255) { return length; }
            int removed = BinaryWordData.Slice(_remaining, 1, 1)[0];
            int added = BinaryWordData.Slice(_remaining, 2 + 4 * removed, 1)[0];
            return 2 + 4 * removed + 3 * added;
        }

        internal bool Toggle(bool inherited) => Byte switch
        {
            0 => false,
            1 => true,
            128 => inherited,
            129 => !inherited,
            _ => throw new InvalidDataException("Invalid binary Word toggle operand.")
        };

    }
}
