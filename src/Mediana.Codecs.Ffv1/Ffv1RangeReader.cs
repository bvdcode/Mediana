// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Ffv1
{
    internal ref struct Ffv1RangeReader
    {
        private static readonly byte[] Increasing = BuildTransitions();
        private readonly ReadOnlySpan<byte> bytes;
        private ReadOnlySpan<byte> transitions;
        private int range = 0xFF00;
        private int low;
        private int offset = 2;
        private int virtualBytes;

        internal Ffv1RangeReader(ReadOnlySpan<byte> data)
        {
            if (data.Length < 2)
            {
                throw new InvalidDataException("The FFV1 range-coded header is truncated.");
            }
            bytes = data;
            low = BinaryPrimitives.ReadUInt16BigEndian(data);
            if (low >= range)
            {
                throw new InvalidDataException("The FFV1 range-coded header starts outside its coding interval.");
            }
            transitions = Increasing;
        }

        internal readonly int BytesRead => offset;
        internal readonly int RiceOffset => offset - 1;

        internal static int DefaultTransition(int index) => Increasing[index];

        internal void SetTransitions(ReadOnlySpan<byte> table) => transitions = table;

        internal bool ReadBit(scoped ref byte state) => ReadBit(ref state, ref range, ref low);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool ReadBit(scoped ref byte state, scoped ref int interval, scoped ref int code)
        {
            int probability = state;
            int upper = interval * probability >> 8;
            int nextRange = interval - upper;
            int nextCode = code;
            bool bit = nextCode >= nextRange;
            if (bit)
            {
                nextCode -= nextRange;
                nextRange = upper;
                state = transitions[probability];
            }
            else
            {
                state = unchecked((byte)(256 - transitions[256 - probability]));
            }
            if (nextRange < 256)
            {
                nextRange <<= 8;
                nextCode = (nextCode << 8) | ReadRefillByte();
            }
            interval = nextRange;
            code = nextCode;
            return bit;
        }

        internal int ReadSymbol(scoped Span<byte> states, bool signed = false)
        {
            ref byte probability = ref MemoryMarshal.GetReference(states[..Ffv1FrameModel.StateBytes]);
            int interval = range;
            int code = low;
            if (ReadBit(ref probability, ref interval, ref code))
            {
                range = interval;
                low = code;
                return 0;
            }
            int exponent = 0;
            while (ReadBit(ref Unsafe.Add(ref probability, 1 + Math.Min(9, exponent)), ref interval, ref code))
            {
                if (++exponent == 31)
                {
                    throw new InvalidDataException("The FFV1 range-coded integer exceeds its supported width.");
                }
            }
            int magnitude = 1;
            for (int power = exponent - 1; power >= 0; power--)
            {
                bool bit = ReadBit(ref Unsafe.Add(ref probability, 22 + Math.Min(9, power)), ref interval, ref code);
                magnitude = 2 * magnitude + (bit ? 1 : 0);
            }
            bool negative = signed && ReadBit(ref Unsafe.Add(ref probability, 11 + Math.Min(10, exponent)), ref interval, ref code);
            range = interval;
            low = code;
            return negative ? -magnitude : magnitude;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadRefillByte()
        {
            if ((uint)offset < (uint)bytes.Length)
            {
                return bytes[offset++];
            }
            return ReadVirtualByte();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private byte ReadVirtualByte()
        {
            if (++virtualBytes > 2)
            {
                throw new InvalidDataException("The FFV1 range-coded payload is truncated.");
            }
            return 0;
        }

        private static byte[] BuildTransitions()
        {
            const long scale = 1L << 32;
            const long adaptation = scale / 20;
            const int maximum = 248;
            const int minimum = 8;
            byte[] result = new byte[256];
            long probability = scale / 2;
            int previous = 0;
            for (int i = 0; i < 128; i++)
            {
                int next = Math.Max(previous + 1, (int)((probability * 256 + scale / 2) >> 32));
                if (previous is > 0 and < 256 && next <= maximum)
                {
                    result[previous] = (byte)next;
                }
                probability += ((scale - probability) * adaptation + scale / 2) >> 32;
                previous = next;
            }
            for (int i = minimum; i <= maximum; i++)
            {
                if (result[i] == 0)
                {
                    probability = ((i * scale + 128) >> 8);
                    probability += ((scale - probability) * adaptation + scale / 2) >> 32;
                    int next = (int)((probability * 256 + scale / 2) >> 32);
                    result[i] = (byte)Math.Clamp(next, Math.Min(i + 1, maximum), maximum);
                }
            }
            return result;
        }
    }
}
