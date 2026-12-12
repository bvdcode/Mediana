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
            byte diagonal = pixels[0];
            byte left = pixels[columns] = (byte)(pixels[columns] + diagonal);
            for (int position = columns + 1; position < pixels.Length; position++)
            {
                byte above = pixels[position - columns];
                byte gradient = (byte)(left + above - diagonal);
                byte prediction = Math.Clamp(gradient, Math.Min(left, above), Math.Max(left, above));
                left = pixels[position] = (byte)(pixels[position] + prediction);
                diagonal = above;
            }
        }
    }
}
