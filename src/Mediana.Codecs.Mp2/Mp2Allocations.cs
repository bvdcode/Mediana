// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Audio;

namespace Mediana.Codecs.Mp2
{
    internal static class Mp2Allocations
    {
        private static ReadOnlySpan<byte> HighRates =>
            [0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 3];

        private static ReadOnlySpan<byte> LowRates => [4, 4, 5, 5, 5, 5, 5, 5, 5, 5, 5, 5];
        private static ReadOnlySpan<byte> Mpeg2 =>
            [6, 6, 6, 6, 5, 5, 5, 5, 5, 5, 5, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7];

        public static ReadOnlySpan<byte> GetRows(Mp2FrameHeader header)
        {
            int rate = header.BitRate / header.ChannelCount;
            if (header.Version == MpegAudioVersion.Mpeg2)
            {
                return Mpeg2;
            }
            if (rate >= 56_000 && (header.SampleRate == 48_000 || rate <= 80_000))
            {
                return HighRates[..27];
            }
            if (rate >= 96_000 && header.SampleRate != 48_000)
            {
                return HighRates;
            }
            return rate <= 48_000 && header.SampleRate != 32_000 ? LowRates[..8] : LowRates;
        }

        public static int CodeBits(int row) => row switch
        {
            0 or 1 or 4 or 6 => 4,
            2 or 5 => 3,
            3 or 7 => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(row))
        };

        public static ReadOnlySpan<byte> Quantizers(int row) => row switch
        {
            0 => [0, 1, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17],
            1 => [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 17],
            2 => [0, 1, 2, 3, 4, 5, 6, 17],
            3 => [0, 1, 2, 17],
            4 => [0, 1, 2, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16],
            5 => [0, 1, 2, 4, 5, 6, 7, 8],
            6 => [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15],
            7 => [0, 1, 2, 4],
            _ => throw new ArgumentOutOfRangeException(nameof(row))
        };
    }
}
