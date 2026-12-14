// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;

namespace Mediana.Codecs.Mp2
{
    internal ref struct Mp2BitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> data = data;
        public int Position { get; private set; }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(int width)
        {
            if (Position > data.Length * 8 - width)
            {
                throw new InvalidDataException("The MPEG Layer II frame ends inside a coded field.");
            }
            int index = Position >> 3;
            int shift = Position & 7;
            int length = shift + width;
            uint window = (uint)data[index] << 16;
            if (length > 8) { window |= (uint)data[index + 1] << 8; }
            if (length > 16) { window |= data[index + 2]; }
            Position += width;
            return (int)(window >> (24 - length)) & ((1 << width) - 1);
        }
    }
}
