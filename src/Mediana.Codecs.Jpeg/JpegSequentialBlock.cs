// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegSequentialBlock
    {
        internal static bool Decode(ref JpegEntropyReader bits, JpegHuffmanTable dc, JpegHuffmanTable ac,
            ref int predictor, scoped Span<int> coefficients)
        {
            int category = dc.DecodeSequential(ref bits, out int difference);
            if (category > 11)
            {
                throw new InvalidDataException("JPEG 8-bit DC difference category exceeds eleven bits.");
            }
            predictor += difference;
            if (predictor is < -2048 or > 2047)
            {
                throw new InvalidDataException("JPEG DC predictor exceeds the supported coefficient range.");
            }
            int symbol = ac.DecodeSequential(ref bits, out int value);
            if (symbol == 0) { return false; }
            coefficients[..64].Clear();
            coefficients[0] = predictor;
            int position = 1;
            while (true)
            {
                int run = symbol >> 4;
                int size = symbol & 15;
                if (size == 0)
                {
                    if (run != 15 || position + 16 > 64)
                    {
                        throw new InvalidDataException("JPEG AC zero run is invalid or exceeds the coefficient block.");
                    }
                    position += 16;
                }
                else
                {
                    position += run;
                    if (size > 10 || position >= 64)
                    {
                        throw new InvalidDataException("JPEG AC coefficient size or zero run is invalid.");
                    }
                    coefficients[JpegTransform.Zigzag[position++]] = value;
                }
                if (position == 64) { break; }
                position = ac.DecodeShortRuns(ref bits, position, coefficients);
                if (position == 64) { break; }
                symbol = ac.DecodeSequential(ref bits, out value);
                if (symbol == 0) { break; }
            }
            return true;
        }
    }
}
