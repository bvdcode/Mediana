// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileDecoder<T> where T : unmanaged, IBinaryInteger<T>
    {
        private Av1ChromaMode ReadChromaMode(int lumaMode, int blockIndex, int width, int height)
        {
            bool cfl = lossless
                ? (width >> sequence.ChromaShiftX) <= 1 && (height >> sequence.ChromaShiftY) <= 1
                : Math.Max(width, height) * 4 <= Av1SequenceHeader.MaximumCflLumaExtent;
            int mode;
            if (cfl)
            {
                mode = symbols.ReadSymbolUnchecked(probabilities.Slice(Av1DefaultCdfs.UvModeCflOffset + lumaMode * 15, 15));
            }
            else
            {
                mode = symbols.ReadSymbolUnchecked(probabilities.Slice(Av1DefaultCdfs.UvModeOffset + lumaMode * 14, 14));
            }
            int alphaU = 0;
            int alphaV = 0;
            int angleDelta = 0;
            if (mode == 13)
            {
                int signs = symbols.ReadSymbolUnchecked(probabilities.Slice(Av1DefaultCdfs.CflSignOffset, 9));
                int uSign = (signs + 1) / 3;
                int vSign = (signs + 1) % 3;
                if (uSign != 0)
                {
                    alphaU = symbols.ReadSymbolUnchecked(probabilities.Slice(Av1DefaultCdfs.CflAlphaOffset + ((uSign - 1) * 3 + vSign) * 17, 17)) + 1;
                    if (uSign == 1) { alphaU = -alphaU; }
                }
                if (vSign != 0)
                {
                    alphaV = symbols.ReadSymbolUnchecked(probabilities.Slice(Av1DefaultCdfs.CflAlphaOffset + ((vSign - 1) * 3 + uSign) * 17, 17)) + 1;
                    if (vSign == 1) { alphaV = -alphaV; }
                }
            }
            else if (mode is >= 1 and <= 8 && blockIndex >= 3)
            {
                angleDelta = symbols.ReadSymbolUnchecked(probabilities.Slice(Av1DefaultCdfs.AngleDeltaOffset + (mode - 1) * 8, 8)) - 3;
            }
            return new(mode, angleDelta, alphaU, alphaV);
        }

        private void PredictChromaFromLuma(int plane, int x, int y, int alpha, int maximumX, int maximumY, int width, int height)
        {
            Span<int> luma = stackalloc int[width * height];
            int subX = sequence.ChromaShiftX;
            int subY = sequence.ChromaShiftY;
            int stride = sequence.Stride;
            int rowDistance = stride * subY;
            int lastX = maximumX - (1 << subX);
            int lastY = maximumY - (1 << subY);
            int sum = 0;
            for (int row = 0; row < height; row++)
            {
                int sourceY = Math.Min((y + row) << subY, lastY) * stride;
                for (int column = 0; column < width; column++)
                {
                    int sourceX = Math.Min((x + column) << subX, lastX);
                    int top = sourceY + sourceX;
                    int bottom = top + rowDistance;
                    int value = (int.CreateTruncating(output[top]) + int.CreateTruncating(output[top + subX]) +
                        int.CreateTruncating(output[bottom]) + int.CreateTruncating(output[bottom + subX])) * 2;
                    luma[row * width + column] = value;
                    sum += value;
                }
            }
            int average = (sum + width * height / 2) / (width * height);
            int offset = sequence.PlaneOffset(plane);
            stride = sequence.PlaneStride(plane);
            for (int row = 0; row < Math.Min(height, sequence.PlaneHeight(plane) - y); row++)
            {
                Span<T> target = output.Slice(offset + (y + row) * stride + x, Math.Min(width, stride - x));
                for (int column = 0; column < target.Length; column++)
                {
                    int scaled = alpha * (luma[row * width + column] - average);
                    int magnitude = (Math.Abs(scaled) + 32) >> 6;
                    int delta = scaled < 0 ? -magnitude : magnitude;
                    target[column] = T.CreateTruncating(Math.Clamp(int.CreateTruncating(target[column]) + delta, 0, (1 << SampleBitDepth) - 1));
                }
            }
        }
    }
}
