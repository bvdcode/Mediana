// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.UtVideo
{
    internal static class UtVideoPlanePredictor
    {
        internal static void Restore(Span<byte> pixels, int columns, UtVideoPrediction prediction)
        {
            switch (prediction)
            {
                case UtVideoPrediction.None:
                    return;
                case UtVideoPrediction.Left:
                    AddLeft(pixels);
                    return;
                case UtVideoPrediction.Gradient:
                    AddLeft(pixels[..columns]);
                    AddGradient(pixels, columns);
                    return;
                case UtVideoPrediction.Median:
                    AddLeft(pixels[..columns]);
                    AddMedian(pixels, columns);
                    return;
                default:
                    throw new InvalidOperationException("The Ut Video predictor is invalid.");
            }
        }

        private static void AddLeft(Span<byte> pixels)
        {
            byte previous = 128;
            for (int x = 0; x < pixels.Length; x++)
            {
                previous = pixels[x] = (byte)(pixels[x] + previous);
            }
        }

        private static void AddGradient(Span<byte> pixels, int columns)
        {
            for (int row = columns; row < pixels.Length; row += columns)
            {
                Span<byte> current = pixels.Slice(row, columns);
                Span<byte> above = pixels.Slice(row - columns, columns);
                byte difference = 0;
                for (int x = 0; x < current.Length; x++)
                {
                    difference = (byte)(difference + current[x]);
                    current[x] = (byte)(above[x] + difference);
                }
            }
        }

        private static void AddMedian(Span<byte> pixels, int columns)
        {
            if (pixels.Length == columns)
            {
                return;
            }
            Span<byte> current = pixels[columns..];
            ReadOnlySpan<byte> top = pixels[..current.Length];
            int diagonal = top[0];
            int left = current[0] = (byte)(current[0] + diagonal);
            for (int position = 1; position < current.Length; position++)
            {
                int above = top[position];
                int gradient = (byte)(left + above - diagonal);
                int difference = left - above;
                int swap = difference & (difference >> 31);
                int lower = above + swap;
                int upper = left - swap;
                int below = gradient - lower;
                gradient -= below & (below >> 31);
                int aboveUpper = upper - gradient;
                int prediction = gradient + (aboveUpper & (aboveUpper >> 31));
                left = current[position] = (byte)(current[position] + prediction);
                diagonal = above;
            }
        }
    }
}
