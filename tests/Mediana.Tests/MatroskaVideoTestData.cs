// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using static Mediana.Tests.MatroskaMetadataTestData;

namespace Mediana.Tests
{
    internal static class MatroskaVideoTestData
    {
        public static byte[] Document(string codec, ulong? period, params byte[][] blocks)
        {
            byte[] track = Track(1, codec, period);
            return MatroskaReaderTestData.Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track),
                MatroskaIndexTestData.Cluster([Unsigned(0xE7, 0), .. blocks]));
        }

        public static byte[] Track(ulong number, string codec, ulong? period, ulong width = 128, ulong height = 80)
        {
            byte[] duration = period is ulong value ? Unsigned(0x23E383, value) : [];
            return Field(0xAE, [.. Unsigned(0xD7, number), .. Unsigned(0x73C5, number), .. Unsigned(0x83, 1),
                .. Field(0x86, Encoding.UTF8.GetBytes(codec)), .. duration,
                .. Field(0xE0, [.. Unsigned(0xB0, width), .. Unsigned(0xBA, height)])]);
        }
    }
}
