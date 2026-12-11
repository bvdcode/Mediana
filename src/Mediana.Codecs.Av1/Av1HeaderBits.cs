// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal ref struct Av1HeaderBits(Span<byte> buffer)
    {
        private readonly Span<byte> destination = buffer;
        private int length;
        private int pending;
        private int bits;

        internal void Write(int value, int width)
        {
            pending = (pending << width) | value;
            bits += width;
            while (bits >= 8)
            {
                bits -= 8;
                destination[length++] = (byte)(pending >> bits);
            }
            pending &= (1 << bits) - 1;
        }

        internal void Flag(bool value) => Write(value ? 1 : 0, 1);

        internal readonly int Finish()
        {
            if (bits == 0) { return length; }
            destination[length] = (byte)(pending << (8 - bits));
            return length + 1;
        }
    }
}
