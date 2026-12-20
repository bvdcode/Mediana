// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Tests
{
    internal static class AacTestPackets
    {
        public static byte[] Mono(bool noise = false)
        {
            AacTestBitWriter writer = new AacTestBitWriter().Write(0, 3).Write(0, 4).Write(100, 8);
            Window(writer);
            if (noise)
            {
                writer.Write(13, 4).Write(1, 5).Write(256, 9).Write(0, 3);
            }
            else
            {
                Spectrum(writer);
            }
            return writer.Write(7, 3).ToArray();
        }

        public static byte[] ZeroSpectrum(int sequence, bool coded)
        {
            AacTestBitWriter writer = new AacTestBitWriter().Write(0, 7).Write(100, 8).Write(sequence, 3).Write(1, 1);
            if (sequence == 2)
            {
                writer.Write(1, 4).Write(127, 7);
            }
            else
            {
                writer.Write(1, 6).Write(0, 1);
            }
            writer.Write(coded ? 1 : 0, 4).Write(1, sequence == 2 ? 3 : 5);
            if (coded)
            {
                writer.Write(0, 1).Write(0, 3).Write(0, sequence == 2 ? 8 : 1);
            }
            else
            {
                writer.Write(0, 3);
            }
            return writer.Write(7, 3).ToArray();
        }

        public static byte[] Stereo(bool intensity = false, int maskMode = 0, bool emptySide = false)
        {
            AacTestBitWriter writer = new AacTestBitWriter().Write(1, 3).Write(0, 4).Write(1, 1);
            Window(writer);
            writer.Write(maskMode, 2);
            if (maskMode == 1)
            {
                writer.Write(1, 1);
            }
            writer.Write(100, 8);
            Spectrum(writer);
            writer.Write(100, 8);
            if (intensity)
            {
                writer.Write(15, 4).Write(1, 5).Write(0, 1).Write(0, 3);
            }
            else if (emptySide)
            {
                writer.Write(0, 4).Write(1, 5).Write(0, 3);
            }
            else
            {
                Spectrum(writer);
            }
            return writer.Write(7, 3).ToArray();
        }

        public static byte[] Elements(params (int Type, int Tag)[] elements)
        {
            AacTestBitWriter writer = new();
            foreach ((int type, int tag) in elements)
            {
                writer.Write(type, 3).Write(tag, 4);
                switch (type)
                {
                    case 0:
                    case 3:
                        writer.Write(100, 8);
                        Window(writer);
                        Spectrum(writer);
                        break;
                    case 1:
                        writer.Write(1, 1);
                        Window(writer);
                        writer.Write(0, 2).Write(100, 8);
                        Spectrum(writer);
                        writer.Write(100, 8);
                        Spectrum(writer);
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(elements));
                }
            }
            return writer.Write(7, 3).ToArray();
        }

        private static void Window(AacTestBitWriter writer) => writer.Write(0, 4).Write(1, 6).Write(0, 1);

        private static void Spectrum(AacTestBitWriter writer) =>
            writer.Write(1, 4).Write(1, 5).Write(0, 1).Write(0, 3).Write(2036, 11);
    }
}
