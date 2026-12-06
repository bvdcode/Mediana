// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Images.Dicom
{
    internal static class DicomSpacing
    {
        public static SampleAspectRatio? Read(ReadOnlySpan<byte> value, int rows, int columns)
        {
            if (value.Trim((byte)' ').IsEmpty) { return null; }
            int delimiter = value.IndexOf((byte)'\\');
            if (delimiter < 0 ||
                !decimal.TryParse(value[..delimiter], NumberStyles.Float, CultureInfo.InvariantCulture, out decimal vertical) ||
                !decimal.TryParse(value[(delimiter + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out decimal horizontal) ||
                vertical < 0 || horizontal < 0 || (vertical == 0 && rows != 1) || (horizontal == 0 && columns != 1))
            {
                throw new InvalidDataException("Invalid DICOM pixel spacing.");
            }
            if (vertical == 0 || horizontal == 0) { return null; }
            if (horizontal == vertical) { return SampleAspectRatio.Square; }

            (BigInteger numerator, int horizontalScale) = Coefficient(horizontal);
            (BigInteger denominator, int verticalScale) = Coefficient(vertical);
            int difference = verticalScale - horizontalScale;
            if (difference > 0) { numerator *= BigInteger.Pow(10, difference); }
            if (difference < 0) { denominator *= BigInteger.Pow(10, -difference); }
            BigInteger divisor = BigInteger.GreatestCommonDivisor(numerator, denominator);
            numerator /= divisor;
            denominator /= divisor;
            if (numerator > int.MaxValue || denominator > int.MaxValue)
            {
                throw new NotSupportedException("DICOM pixel spacing exceeds the supported sample aspect ratio precision.");
            }
            return new((int)numerator, (int)denominator);
        }

        private static (BigInteger Coefficient, int Scale) Coefficient(decimal value)
        {
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(value, bits);
            BigInteger coefficient = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
            return (coefficient, (bits[3] >> 16) & 0xff);
        }
    }
}
