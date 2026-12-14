// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    /// <summary>Compression ID parameters for a VC-3 coding unit.</summary>
    public readonly record struct Vc3CompressionProfile(int Id, string Name, int StoredWidth, int StoredHeight,
        int UnitBytes, int ReferenceBytes, int QuantizationTable, int EntropyTable, bool SeparateFields, int MinimumVersion)
    {
        public bool IsHighResolution => ReferenceBytes != 0;

        public static Vc3CompressionProfile Get(int id) => id switch
        {
            1235 => new(id, "DNxHD 1235", 1920, 1080, 917504, 0, 1, 1, false, 1),
            1237 => new(id, "DNxHD 1237", 1920, 1080, 606208, 0, 2, 2, false, 1),
            1238 => new(id, "DNxHD 1238", 1920, 1080, 917504, 0, 3, 3, false, 1),
            1241 => new(id, "DNxHD 1241", 1920, 540, 458752, 0, 4, 1, true, 1),
            1242 => new(id, "DNxHD 1242", 1920, 540, 303104, 0, 5, 2, true, 1),
            1243 => new(id, "DNxHD 1243", 1920, 540, 458752, 0, 6, 3, true, 1),
            1244 => new(id, "DNxHD 1244", 1440, 540, 303104, 0, 7, 2, true, 1),
            1250 => new(id, "DNxHD 1250", 1280, 720, 458752, 0, 8, 4, false, 1),
            1251 => new(id, "DNxHD 1251", 1280, 720, 458752, 0, 9, 5, false, 1),
            1252 => new(id, "DNxHD 1252", 1280, 720, 303104, 0, 10, 6, false, 1),
            1253 => new(id, "DNxHD 1253", 1920, 1080, 188416, 0, 2, 2, false, 1),
            1256 => new(id, "DNxHD 1256", 1920, 1080, 1835008, 0, 11, 1, false, 2),
            1258 => new(id, "DNxHD 1258", 960, 720, 212992, 0, 10, 6, false, 2),
            1259 => new(id, "DNxHD 1259", 1440, 1080, 417792, 0, 2, 2, false, 2),
            1260 => new(id, "DNxHD 1260", 1440, 1080, 417792, 0, 7, 2, false, 2),
            1270 => new(id, "DNxHR 444", 0, 0, 0, 1835008, 11, 1, false, 3),
            1271 => new(id, "DNxHR HQX", 0, 0, 0, 917504, 1, 1, false, 3),
            1272 => new(id, "DNxHR HQ", 0, 0, 0, 917504, 3, 3, false, 3),
            1273 => new(id, "DNxHR SQ", 0, 0, 0, 606208, 2, 2, false, 3),
            1274 => new(id, "DNxHR LB", 0, 0, 0, 188416, 2, 2, false, 3),
            1300 => new(id, "VC-3 1300", 0, 0, 0, 917504, 11, 3, false, 5),
            1301 => new(id, "VC-3 1301", 0, 0, 0, 606208, 11, 2, false, 5),
            _ => throw new NotSupportedException($"VC-3 compression ID {id} is not supported."),
        };

        internal int GetFixedUnitSize(int columns, int rows, bool dctAlpha)
        {
            if (!IsHighResolution)
            {
                return dctAlpha ? UnitBytes + UnitBytes / 2 : UnitBytes;
            }
            const int alignment = 4096;
            const int fullHdMacroblocks = 8160;
            long bytes = (long)columns * rows * ReferenceBytes;
            int scale = dctAlpha ? 3 : 2;
            long size = (bytes * scale + (long)fullHdMacroblocks * alignment) / (2L * fullHdMacroblocks * alignment);
            return checked((int)Math.Max(2, size) * alignment);
        }
    }
}
