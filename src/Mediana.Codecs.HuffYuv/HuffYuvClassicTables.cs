// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.HuffYuv
{
    internal static class HuffYuvClassicTables
    {
        private static readonly HuffYuvCodebook Luma = Create(
            "2224234587E809100A180B170C100D0A0E080F0810081114100ACFCECDEC0B080A1509170808C7464544",
            "0309050C0A23201D1B32302D2C29272549464441403D3A383532312E2C292624" +
            "44413F3D3A373533302E2D2B292726242321201E1D1B1A19302F2E2C2B292827" +
            "25242322201F1E1C1B1A1817161413252322211F1E1D1B1A1817151412110F1D" +
            "1B1A1816151311100E1A1917151312100F1B1917151311100E1A19171512110E" +
            "0C11130D0409020B0107080010030E060C0A050F120B0A0D0F10131416181B0F" +
            "121416181A0E111416181B0F121417191C101316191C202415191D21262A2D31" +
            "1C1F2225282A2C2F3132343638393B3C3E40424345232527282A2B2D2F303334" +
            "3637393B3C3E3F424345474826282A2B2E2F31331A1C1E1F212212130B0D0708");

        private static readonly HuffYuvCodebook Chroma = Create(
            "422425262728294B4C4D6EEF90515253545576B73839585938599A393A391A8D39383A393A39B877D6F574535231504F4E4D2C4B29282726252422",
            "03010202020203030705070508060B09070D0B0A090807050907060407050807" +
            "0B080D0B130F16171421201C1B1D334D2B2D4C512E524B3738903A503C4A933F" +
            "8F4142434445464748494A4B4C4D4E4F505152535455565758595A5B1B1E1516" +
            "110E050664362F3233356A6B6C6D6E6F707172730475765C5E797A037C670201" +
            "0081828378777E7D88898A8B8C8D8E868784856840653E39665F5D3B3D1C6160" +
            "3431301D2019182E17622D2C2B142A29131263280F2726100D0C0B250A090824" +
            "07807F697B74232221911F4F2A924E1A533031322C2F1A1F1E1211131518190D" +
            "0E10111214150C0E0F090A0609060508060C080A070906040602020303030302");

        internal static HuffYuvTables Yuv { get; } = new(Luma, Chroma, Chroma);
        internal static HuffYuvTables Rgb { get; } = new(Luma, Luma, Luma);

        private static HuffYuvCodebook Create(string encodedLengths, string encodedCodes)
        {
            Span<byte> lengths = stackalloc byte[HuffYuvCodebook.Symbols];
            int position = 0;
            HuffYuvCodebook.ReadLengths(Convert.FromHexString(encodedLengths), lengths, ref position);
            ReadOnlySpan<byte> codeBytes = Convert.FromHexString(encodedCodes);
            Span<uint> codes = stackalloc uint[HuffYuvCodebook.Symbols];
            for (int i = 0; i < codes.Length; i++)
            {
                codes[i] = codeBytes[i];
            }
            return new(lengths, codes);
        }
    }
}
