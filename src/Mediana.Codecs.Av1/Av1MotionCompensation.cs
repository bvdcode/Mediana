// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.Av1
{
    internal static class Av1MotionCompensation
    {
        internal static void Apply<T>(Span<T> output, Av1SequenceHeader target, Av1StoredPicture reference,
            int plane, int x, int y, int width, int height, Av1MotionBlock motion, int predictionWidth, int predictionHeight, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
            => Convolve<T>(new(output[target.PlaneOffset(plane)..], target.PlaneStride(plane)), target, reference, plane, x, y, width, height, motion, default, predictionWidth, predictionHeight, bitDepth: bitDepth);

        internal static void Predict<T>(Span<T> output, Av1SequenceHeader target, Av1StoredPicture reference,
            int plane, int x, int y, int width, int height, Av1MotionBlock motion, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
            => Convolve<T>(new(output, width, x, y), target, reference, plane, x, y, width, height, motion, default, width, height, bitDepth: bitDepth);

        internal static void PredictUnscaled(Span<byte> output, Av1SequenceHeader geometry, ReadOnlySpan<byte> reference,
            int plane, int x, int y, int width, int height, Av1MotionBlock motion) =>
            Convolve<byte>(new(output, width, x, y), geometry, geometry, reference[geometry.PlaneOffset(plane)..],
                plane, x, y, width, height, motion, default, width, height, 8);

        internal static void ApplyCompound<T>(Span<T> output, Av1SequenceHeader target, Av1StoredPicture first, Av1StoredPicture second,
            int plane, int x, int y, int width, int height, Av1MotionBlock motion, Av1CompoundPrediction compound, int predictionWidth, int predictionHeight,
            Span<byte> mask = default, int maskStride = 0, Av1WarpParameters firstWarp = default, Av1WarpParameters secondWarp = default, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
        {
            Span<ushort> prediction = stackalloc ushort[width * height];
            Av1PredictionDestination<T> destination = new(output[target.PlaneOffset(plane)..], target.PlaneStride(plane));
            Convolve(destination, target, first, plane, x, y, width, height, motion, new(prediction, bitDepth: bitDepth), predictionWidth, predictionHeight, firstWarp, bitDepth);
            motion.Row = motion.SecondRow;
            motion.Column = motion.SecondColumn;
            Av1CompoundBlend<T> blend = new(prediction, compound, mask, maskStride, target.PlaneShiftX(plane), target.PlaneShiftY(plane), plane == 0, bitDepth);
            Convolve(destination, target, second, plane, x, y, width, height, motion, blend, predictionWidth, predictionHeight, secondWarp, bitDepth);
        }

        private static void Convolve<T>(Av1PredictionDestination<T> destination, Av1SequenceHeader target, Av1StoredPicture reference,
            int plane, int x, int y, int width, int height, Av1MotionBlock motion, Av1CompoundBlend<T> blend, int predictionWidth, int predictionHeight, Av1WarpParameters warp = default, int bitDepth = 8) where T : unmanaged, IBinaryInteger<T>
        {
            if (warp.IsValid)
            {
                Av1WarpPrediction.Predict(destination, target, reference, plane, x, y, width, height, warp, blend, bitDepth);
                return;
            }
            Av1SequenceHeader source = reference.PixelGeometry;
            ReadOnlySpan<T> pixels = MemoryMarshal.Cast<byte, T>(reference.Pixels.Memory.Span)[source.PlaneOffset(plane)..];
            Convolve(destination, target, source, pixels, plane, x, y, width, height, motion, blend, predictionWidth, predictionHeight, bitDepth);
        }

        private static void Convolve<T>(Av1PredictionDestination<T> destination, Av1SequenceHeader target, Av1SequenceHeader source,
            ReadOnlySpan<T> pixels, int plane, int x, int y, int width, int height, Av1MotionBlock motion, Av1CompoundBlend<T> blend,
            int predictionWidth, int predictionHeight, int bitDepth) where T : unmanaged, IBinaryInteger<T>
        {
            Av1InterPrecision<T> precision = new(bitDepth);
            if (source.Width > target.Width * 2 || source.Height > target.Height * 2 ||
                target.Width > source.Width * 16 || target.Height > source.Height * 16)
            {
                throw new InvalidDataException("The AV1 reference scaling ratio exceeds the permitted range.");
            }
            int subX = target.PlaneShiftX(plane);
            int subY = target.PlaneShiftY(plane);
            int sourceWidth = source.PlaneVisibleWidth(plane);
            int sourceHeight = source.PlaneVisibleHeight(plane);
            int sourceStride = source.PlaneStride(plane);
            int scaleX = ((source.Width << 14) + target.Width / 2) / target.Width;
            int scaleY = ((source.Height << 14) + target.Height / 2) / target.Height;
            int startX = Scale(x, motion.Column, subX, scaleX);
            int startY = Scale(y, motion.Row, subY, scaleY);
            int stepX = (scaleX + 8) >> 4;
            int stepY = (scaleY + 8) >> 4;
            const int unitStep = Av1InterpolationKernel.UnitStep;
            const int positionBits = Av1InterpolationKernel.PositionBits;
            if (stepX == unitStep && stepY == unitStep && (startX & (unitStep - 1)) == 32 && (startY & (unitStep - 1)) == 32)
            {
                if (blend.Active)
                {
                    for (int row = 0; row < height; row++)
                    {
                        int sourceY = Math.Clamp((startY >> positionBits) + row, 0, sourceHeight - 1);
                        Span<T> result = destination.Row(x, y + row, width);
                        for (int column = 0; column < width; column++)
                        {
                            int sourceX = Math.Clamp((startX >> positionBits) + column, 0, sourceWidth - 1);
                            int value = int.CreateTruncating(pixels[sourceY * sourceStride + sourceX]) << precision.PostShift;
                            T color = blend.Apply(row, column, width, value);
                            if (blend.Second) { result[column] = color; }
                        }
                    }
                    return;
                }
                CopyInteger(pixels, sourceStride, sourceWidth, sourceHeight, destination,
                    x, y, width, height, startX >> positionBits, startY >> positionBits);
                return;
            }
            int filterX = SelectFilter(motion.FilterX, predictionWidth);
            int filterY = SelectFilter(motion.FilterY, predictionHeight);
            Av1InterpolationKernel horizontal = new(filterX, startX);
            Av1InterpolationKernel initialVertical = new(filterY, startY);
            const int taps = Av1InterpolationKernel.MaximumTaps;
            Span<int> intermediate = stackalloc int[taps * width];
            Span<int> cachedRows = stackalloc int[taps];
            Span<int> verticallyFiltered = stackalloc int[width];
            cachedRows.Fill(int.MinValue);
            for (int row = 0; row < height; row++)
            {
                int positionY = startY + row * stepY;
                Av1InterpolationKernel vertical = stepY == unitStep ? initialVertical : new(filterY, positionY);
                int firstRow = (positionY >> positionBits) + vertical.Offset;
                for (int tap = 0; tap < vertical.Coefficients.Length; tap++)
                {
                    int sampleY = firstRow + tap;
                    int cache = sampleY & (taps - 1);
                    if (cachedRows[cache] == sampleY) { continue; }
                    int offset = Math.Clamp(sampleY, 0, sourceHeight - 1) * sourceStride;
                    Av1SubpixelConvolution.Horizontal(pixels.Slice(offset, sourceWidth),
                        intermediate.Slice(cache * width, width), startX, stepX, filterX, horizontal, precision.HorizontalShift);
                    cachedRows[cache] = sampleY;
                }
                Av1SubpixelConvolution.Vertical(intermediate, verticallyFiltered, firstRow, vertical.Coefficients);
                Span<T> result = destination.Row(x, y + row, width);
                if (!blend.Active)
                {
                    int rounding = 1 << (precision.VerticalShift - 1);
                    for (int column = 0; column < width; column++)
                    {
                        int sample = (verticallyFiltered[column] + rounding) >> precision.VerticalShift;
                        result[column] = T.CreateTruncating(Math.Clamp(sample, 0, precision.Maximum));
                    }
                }
                else
                {
                    blend.WriteConvolvedRow(result, verticallyFiltered, row);
                }
            }
        }

        private static void CopyInteger<T>(ReadOnlySpan<T> source, int sourceStride, int sourceWidth, int sourceHeight,
            Av1PredictionDestination<T> destination, int x, int y, int width, int height, int sourceX, int sourceY) where T : unmanaged, IBinaryInteger<T>
        {
            int left = Math.Min(width, Math.Max(0, -sourceX));
            int start = Math.Clamp(sourceX, 0, sourceWidth - 1);
            int count = Math.Min(width - left, sourceWidth - start);
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<T> input = source.Slice(Math.Clamp(sourceY + row, 0, sourceHeight - 1) * sourceStride, sourceWidth);
                Span<T> output = destination.Row(x, y + row, width);
                output[..left].Fill(input[0]);
                input.Slice(start, count).CopyTo(output[left..]);
                output[(left + count)..].Fill(input[^1]);
            }
        }

        private static int Scale(int position, int motion, int subsampling, int scale)
        {
            long original = (position << 4) + ((2 * motion) >> subsampling) + 8;
            long scaled = original * scale - (8 << 14);
            int rounded = checked((int)((Math.Abs(scaled) + 128) >> 8));
            return (scaled < 0 ? -rounded : rounded) + 32;
        }

        private static int SelectFilter(int filter, int extent) => filter switch
        {
            0 or 2 when extent <= 4 => 4,
            1 when extent <= 4 => 5,
            0 or 1 or 2 or 3 => filter,
            _ => throw new InvalidDataException("The AV1 interpolation filter is invalid.")
        };
    }
}
