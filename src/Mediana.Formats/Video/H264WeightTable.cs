// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal record H264WeightTable(int LumaDenominator, int ChromaDenominator, IReadOnlyList<H264PredictionWeight> Entries)
    {
        public static (H264WeightTable? L0, H264WeightTable? L1) Read(ref H264BitReader bits, int referencesL0,
            int referencesL1, bool hasChroma = true, bool retain = true)
        {
            if (referencesL0 is < 1 or > 32 || referencesL1 is < 0 or > 32)
            {
                throw new InvalidDataException("Invalid H.264 prediction weight reference counts.");
            }
            int lumaDenominator = bits.ReadUe(7);
            int chromaDenominator = hasChroma ? bits.ReadUe(7) : 0;
            H264WeightTable? l0 = ReadEntries(ref bits, referencesL0, lumaDenominator, chromaDenominator, hasChroma, retain);
            H264WeightTable? l1 = referencesL1 == 0 ? null
                : ReadEntries(ref bits, referencesL1, lumaDenominator, chromaDenominator, hasChroma, retain);
            return (l0, l1);
        }

        private static H264WeightTable? ReadEntries(ref H264BitReader bits, int referenceCount, int lumaDenominator,
            int chromaDenominator, bool hasChroma, bool retain)
        {
            H264PredictionWeight[]? weights = retain ? new H264PredictionWeight[referenceCount] : null;
            for (int index = 0; index < referenceCount; index++)
            {
                int lumaWeight = 1 << lumaDenominator;
                int lumaOffset = 0;
                int cbWeight = 1 << chromaDenominator;
                int crWeight = cbWeight;
                int cbOffset = 0;
                int crOffset = 0;
                if (bits.ReadFlag())
                {
                    lumaWeight = bits.ReadSe(-128, 127);
                    lumaOffset = bits.ReadSe(-128, 127);
                }
                if (hasChroma && bits.ReadFlag())
                {
                    cbWeight = bits.ReadSe(-128, 127);
                    cbOffset = bits.ReadSe(-128, 127);
                    crWeight = bits.ReadSe(-128, 127);
                    crOffset = bits.ReadSe(-128, 127);
                }
                if (weights is not null)
                {
                    weights[index] = new H264PredictionWeight(lumaWeight, lumaOffset, cbWeight, cbOffset, crWeight, crOffset);
                }
            }
            return weights is null ? null : new H264WeightTable(lumaDenominator, chromaDenominator, Array.AsReadOnly(weights));
        }
    }
}
