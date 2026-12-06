// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Mpeg4Visual
{
    internal readonly record struct Mpeg4GlobalMotion(
        Mpeg4GlobalMotionAxis X, Mpeg4GlobalMotionAxis Y, int FractionBits, int AffineShift, bool LegacyDivx)
    {
        internal static Mpeg4GlobalMotion Create(Mpeg4SpriteTrajectory trajectory, Mpeg4VisualConfiguration config, bool legacyDivx)
        {
            int fractionBits = config.SpriteAccuracy + 1;
            int samplesPerPixel = 1 << fractionBits;
            int displacementScale = legacyDivx ? 1 : samplesPerPixel / 2;
            int originX = trajectory.Origin.X * displacementScale;
            int originY = trajectory.Origin.Y * displacementScale;
            if (trajectory.Horizontal == default && trajectory.Vertical == default)
            {
                return new(new(originX, ChromaTranslation(originX, config.SpritePoints), samplesPerPixel, 0),
                    new(originY, ChromaTranslation(originY, config.SpritePoints), 0, samplesPerPixel), fractionBits, 0, legacyDivx);
            }

            int widthScale = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(2, config.Width));
            int heightScale = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(2, config.Height));
            int relativePrecision = 16 / samplesPerPixel;
            long dxX = 16L * widthScale + VirtualDisplacement(trajectory.Horizontal.X, widthScale, config.Width);
            long dxY = VirtualDisplacement(trajectory.Horizontal.Y, widthScale, config.Width);
            long dyX = -dxY;
            long dyY = dxX;
            int virtualExtent = widthScale;
            if (config.SpritePoints == 3)
            {
                virtualExtent = Math.Max(widthScale, heightScale);
                dyX = VirtualDisplacement(trajectory.Vertical.X, heightScale, config.Height) * (virtualExtent / heightScale);
                dyY = (16L * heightScale + VirtualDisplacement(trajectory.Vertical.Y, heightScale, config.Height)) * (virtualExtent / heightScale);
                dxX *= virtualExtent / widthScale;
                dxY *= virtualExtent / widthScale;
            }
            int denominator = virtualExtent * relativePrecision;
            int shift = BitOperations.Log2((uint)denominator);
            return new(AffineAxis(originX, dxX, dyX), AffineAxis(originY, dxY, dyY), fractionBits, shift, legacyDivx);

            long VirtualDisplacement(int displacement, int virtualSize, int actualSize) =>
                RoundDivide((long)displacement * displacementScale * relativePrecision * virtualSize, actualSize);

            Mpeg4GlobalMotionAxis AffineAxis(int origin, long dx, long dy) => new(
                (long)origin * denominator + denominator / 2,
                2L * denominator * origin + dx + dy - 16L * virtualExtent + 2 * denominator,
                dx, dy);
        }

        internal (int X, int Y) AverageVector(int x, int y, int forwardCode, bool quarterPel)
        {
            int limit = 1 << (forwardCode + 4);
            return (AverageAxis(X, x, y, limit, quarterPel, vertical: false),
                AverageAxis(Y, x, y, limit, quarterPel, vertical: true));
        }

        private int AverageAxis(Mpeg4GlobalMotionAxis axis, int x, int y, int limit, bool quarterPel, bool vertical)
        {
            int samplesPerPixel = 1 << FractionBits;
            int motionUnits = quarterPel ? 4 : 2;
            if (AffineShift == 0)
            {
                long scaled = axis.LumaOrigin * motionUnits;
                long displacement = LegacyDivx && samplesPerPixel >= motionUnits
                    ? scaled / samplesPerPixel : RoundDivide(scaled, samplesPerPixel);
                return (int)Math.Clamp(displacement, -limit, limit - 1);
            }

            long identityStep = (long)samplesPerPixel << AffineShift;
            long horizontal = vertical ? axis.AlongX : axis.AlongX - identityStep;
            long verticalStep = vertical ? axis.AlongY - identityStep : axis.AlongY;
            long origin = axis.LumaOrigin + horizontal * x + verticalStep * y;
            long sum = 0;
            for (int row = 0; row < 16; row++)
            {
                long coordinate = origin + verticalStep * row;
                for (int column = 0; column < 16; column++, coordinate += horizontal)
                {
                    sum += coordinate >> AffineShift;
                }
            }
            return (int)Math.Clamp(RoundDivide(sum * motionUnits, 256 * samplesPerPixel), -limit, limit - 1);
        }

        internal void PredictPlane(Span<byte> target, ReadOnlySpan<byte> reference, int stride, int height,
            int width, int visibleHeight, int x, int y, int blockSize, bool noRounding, bool chroma)
        {
            int mask = (1 << FractionBits) - 1;
            int scale = mask + 1;
            int interpolationRound = scale * scale / 2 - (noRounding ? 1 : 0);
            int coordinateShift = AffineShift;
            long xStepX = X.AlongX, xStepY = Y.AlongX, yStepX = X.AlongY, yStepY = Y.AlongY;
            long originX, originY;
            if (AffineShift == 0)
            {
                originX = TranslationStart(x, width, blockSize, chroma ? X.ChromaOrigin : X.LumaOrigin);
                originY = TranslationStart(y, visibleHeight, blockSize, chroma ? Y.ChromaOrigin : Y.LumaOrigin);
                if (((originX | originY) & (mask >> 1)) == 0)
                {
                    int halfShift = FractionBits - 1;
                    int motionX = (int)(originX >> halfShift) - 2 * x;
                    int motionY = (int)(originY >> halfShift) - 2 * y;
                    Mpeg4MotionCompensation.PredictHalf(target, reference, stride, height, x, y,
                        blockSize, blockSize, motionX, motionY, noRounding, average: false);
                    return;
                }
            }
            else if (chroma)
            {
                originX = X.ChromaOrigin + 4 * (xStepX * x + yStepX * y);
                originY = Y.ChromaOrigin + 4 * (xStepY * x + yStepY * y);
                coordinateShift += 2;
                xStepX *= 4; xStepY *= 4; yStepX *= 4; yStepY *= 4;
            }
            else
            {
                originX = X.LumaOrigin + xStepX * x + yStepX * y;
                originY = Y.LumaOrigin + xStepY * x + yStepY * y;
            }

            int resultShift = FractionBits * 2;
            for (int row = 0; row < blockSize; row++)
            {
                long rowX = originX + row * yStepX;
                long rowY = originY + row * yStepY;
                Span<byte> output = target.Slice((y + row) * stride + x, blockSize);
                for (int column = 0; column < blockSize; column++, rowX += xStepX, rowY += xStepY)
                {
                    int sourceX = (int)(rowX >> coordinateShift), sourceY = (int)(rowY >> coordinateShift);
                    int integerX = sourceX >> FractionBits, integerY = sourceY >> FractionBits;
                    int left = Math.Clamp(integerX, 0, stride - 1), right = Math.Clamp(integerX + 1, 0, stride - 1);
                    int top = Math.Clamp(integerY, 0, height - 1) * stride, bottom = Math.Clamp(integerY + 1, 0, height - 1) * stride;
                    int fx = sourceX & mask, fy = sourceY & mask;
                    int upper = reference[top + left] * (scale - fx) + reference[top + right] * fx;
                    int lower = reference[bottom + left] * (scale - fx) + reference[bottom + right] * fx;
                    output[column] = (byte)((upper * (scale - fy) + lower * fy + interpolationRound) >> resultShift);
                }
            }
        }

        private long TranslationStart(int position, int visibleSize, int blockSize, long displacement)
        {
            long integer = Math.Clamp(position + (displacement >> FractionBits), -blockSize, visibleSize);
            long fraction = integer == visibleSize ? 0 : displacement & ((1 << FractionBits) - 1);
            return (integer << FractionBits) + fraction;
        }

        private static int ChromaTranslation(int value, int points) => points == 1 ? (value >> 1) | (value & 1) : (value + 1) >> 1;

        private static long RoundDivide(long value, int divisor) => value >= 0 ? (value + divisor / 2) / divisor : (value - divisor / 2) / divisor;
    }
}
