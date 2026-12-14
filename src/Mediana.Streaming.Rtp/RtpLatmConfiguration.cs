// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    internal record RtpLatmConfiguration(byte[] AudioSpecificConfig, int Subframes)
    {
        public static RtpLatmConfiguration? Read(ReadOnlySpan<byte> encoded, ref RtpBitReader bits)
        {
            int version = bits.Read(1);
            if (version == 1)
            {
                if (bits.Read(1) != 0)
                {
                    return null;
                }
                _ = ReadValue(ref bits);
            }
            bool synchronous = bits.Read(1) != 0;
            int subframes = bits.Read(6) + 1;
            if (!synchronous || bits.Read(4) != 0 || bits.Read(3) != 0)
            {
                return null;
            }

            byte[]? config;
            if (version == 0)
            {
                int begin = bits.Position;
                int end = begin;
                config = AacConfiguration.ReadEmbeddedAudioSpecificConfig(encoded, ref end, out _);
                if (config is null)
                {
                    return null;
                }
                bits.Skip(end - begin);
            }
            else
            {
                uint length = ReadValue(ref bits);
                if (length == 0 || length > bits.Remaining)
                {
                    throw new InvalidDataException("The LATM AudioSpecificConfig length is invalid.");
                }
                config = ReadPadded(ref bits, (int)length);
            }

            if (bits.Read(3) != 0)
            {
                return null;
            }
            bits.Skip(8);
            if (bits.Read(1) != 0)
            {
                return null;
            }
            if (bits.Read(1) != 0)
            {
                bits.Skip(8);
            }
            return new(config, subframes);
        }

        private static uint ReadValue(ref RtpBitReader bits) =>
            unchecked((uint)bits.Read(8 * (1 + bits.Read(2))));

        private static byte[] ReadPadded(ref RtpBitReader bits, int length)
        {
            byte[] bytes = new byte[(length + 7) / 8];
            for (int i = 0; i < bytes.Length; i++)
            {
                int count = Math.Min(8, length - i * 8);
                bytes[i] = (byte)(bits.Read(count) << (8 - count));
            }
            return bytes;
        }
    }
}
