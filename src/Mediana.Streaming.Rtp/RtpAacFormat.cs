// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Streaming.Rtp
{
    internal record RtpAacFormat(
        int SizeLength, int IndexLength, int IndexDeltaLength, int CompositionDeltaLength, int DecodeDeltaLength,
        bool RandomAccess, int AuxiliarySizeLength, int ConstantSize, int ConstantDuration, int MaxDisplacement,
        bool Fragmentation)
    {
        public bool HasHeaders => SizeLength != 0 || IndexLength != 0 || IndexDeltaLength != 0 ||
            CompositionDeltaLength != 0 || DecodeDeltaLength != 0 || RandomAccess;

        public static RtpAacFormat? Read(RtpFormatParameters parameters)
        {
            string? mode = parameters.Get("mode");
            if (mode is null ||
                (!mode.Equals("AAC-hbr", StringComparison.OrdinalIgnoreCase) &&
                !mode.Equals("AAC-lbr", StringComparison.OrdinalIgnoreCase) &&
                !mode.Equals("generic", StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }
            if (parameters.ReadNonnegative("streamStateIndication") != 0)
            {
                return null;
            }
            int constantSize = parameters.ReadNonnegative("constantSize");
            int sizeLength = ReadWidth(parameters, "sizeLength");
            int indexLength = ReadWidth(parameters, "indexLength");
            int indexDeltaLength = ReadWidth(parameters, "indexDeltaLength");
            int randomAccess = parameters.ReadNonnegative("randomAccessIndication");
            if ((sizeLength != 0 && constantSize != 0) || (indexLength == 0) != (indexDeltaLength == 0) || randomAccess > 1)
            {
                throw new InvalidDataException("Inconsistent MPEG-4 RTP access-unit header parameters.");
            }

            return new(sizeLength, indexLength, indexDeltaLength, ReadWidth(parameters, "CTSDeltaLength"),
                ReadWidth(parameters, "DTSDeltaLength"), randomAccess == 1, ReadWidth(parameters, "auxiliaryDataSizeLength"),
                constantSize, parameters.ReadNonnegative("constantDuration"), parameters.ReadNonnegative("maxDisplacement"),
                !mode.Equals("AAC-lbr", StringComparison.OrdinalIgnoreCase));
        }

        private static int ReadWidth(RtpFormatParameters parameters, string name)
        {
            int width = parameters.ReadNonnegative(name);
            if (width > 32)
            {
                throw new NotSupportedException($"The MPEG-4 RTP field {name} exceeds 32 bits.");
            }
            return width;
        }
    }
}
