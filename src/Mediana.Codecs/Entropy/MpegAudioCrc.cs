// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Entropy
{
    internal static class MpegAudioCrc
    {
        public static ushort Update(ushort state, ReadOnlySpan<byte> data)
        {
            uint value = state;
            foreach (byte item in data)
            {
                value ^= (uint)item << 8;
                for (int bit = 0; bit < 8; bit++)
                {
                    value = ((value << 1) ^ ((value & 0x8000) != 0 ? 0x8005u : 0)) & 0xffff;
                }
            }
            return (ushort)value;
        }

        public static ushort UpdateBits(ushort state, ReadOnlySpan<byte> data, int bitCount)
        {
            int complete = bitCount / 8;
            uint value = Update(state, data[..complete]);
            int tail = bitCount % 8;
            if (tail != 0)
            {
                value ^= ((uint)data[complete] & (0xffu << (8 - tail))) << 8;
                for (int bit = 0; bit < tail; bit++)
                {
                    value = ((value << 1) ^ ((value & 0x8000) != 0 ? 0x8005u : 0)) & 0xffff;
                }
            }
            return (ushort)value;
        }
    }
}
