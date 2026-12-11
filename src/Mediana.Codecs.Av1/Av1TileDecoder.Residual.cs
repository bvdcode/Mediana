// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;

namespace Mediana.Codecs.Av1
{
    internal ref partial struct Av1TileDecoder<T> where T : unmanaged, IBinaryInteger<T>
    {
        private void Residual(int row, int column, int width, int height, bool skip, Av1IntraMode luma,
            bool hasChroma, Av1ChromaMode chroma, scoped Av1PalettePrediction<T> palette,
            Av1TransformSize lumaTransform, bool inter = false)
        {
            Av1TransformSize chromaTransform = new(4, 4);
            if (hasChroma && !lossless)
            {
                int chromaWidth = (width * 4) >> sequence.ChromaShiftX;
                int chromaHeight = (height * 4) >> sequence.ChromaShiftY;
                chromaTransform = new(Math.Clamp(chromaWidth, 4, 32), Math.Clamp(chromaHeight, 4, 32));
            }
            int capacity = Math.Max(lumaTransform.Width * lumaTransform.Height, chromaTransform.Width * chromaTransform.Height);
            Span<int> residual = stackalloc int[capacity];
            int lumaEndX = 0;
            int lumaEndY = 0;
            if (chroma.Mode == 13)
            {
                lumaEndX = LumaTransformEnd(column, width, sequence.MiColumns, lumaTransform.Width4);
                lumaEndY = LumaTransformEnd(row, height, sequence.MiRows, lumaTransform.Height4);
            }
            int planes = hasChroma ? 3 : 1;
            for (int unitY = 0; unitY < height; unitY += 16)
            {
                for (int unitX = 0; unitX < width; unitX += 16)
                {
                    for (int plane = 0; plane < planes; plane++)
                    {
                        int subX = sequence.PlaneShiftX(plane);
                        int subY = sequence.PlaneShiftY(plane);
                        int planeColumn = column >> subX;
                        int planeRow = row >> subY;
                        int blockWidth = Math.Max(1, width >> subX);
                        int blockHeight = Math.Max(1, height >> subY);
                        int codedWidth = Math.Min(blockWidth, sequence.PlaneColumns(plane) - planeColumn);
                        int codedHeight = Math.Min(blockHeight, sequence.PlaneRows(plane) - planeRow);
                        int startX = unitX >> subX;
                        int startY = unitY >> subY;
                        int endX = Math.Min(startX + (16 >> subX), codedWidth);
                        int endY = Math.Min(startY + (16 >> subY), codedHeight);
                        Av1TransformSize size = plane == 0 ? lumaTransform : chromaTransform;
                        if (inter && plane == 0 && !lossless)
                        {
                            InterTransformTree(row, column, width, height, startX, startY,
                                Math.Min(16, width - startX) * 4, Math.Min(16, height - startY) * 4, skip, residual);
                            continue;
                        }
                        for (int y = startY; y < endY; y += size.Height4)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            for (int x = startX; x < endX; x += size.Width4)
                            {
                                TransformBlock(plane, row, column, lumaEndX, lumaEndY, x, y, blockWidth, blockHeight,
                                    skip, plane == 0 ? luma : new(chroma.Mode, chroma.AngleDelta), chroma, palette, size, residual[..(size.Width * size.Height)], inter);
                            }
                        }
                    }
                }
            }
        }

        private static int LumaTransformEnd(int start, int blocks, int codedBlocks, int transformBlocks)
        {
            int coded = Math.Min(blocks, codedBlocks - start);
            return (start + ((coded + transformBlocks - 1) & -transformBlocks)) * 4;
        }

        private void TransformBlock(int plane, int row, int column, int lumaEndX, int lumaEndY, int x, int y, int blockWidth, int blockHeight,
            bool skip, Av1IntraMode prediction, Av1ChromaMode chroma, scoped Av1PalettePrediction<T> palette, Av1TransformSize size, scoped Span<int> residual, bool inter)
        {
            int x4 = (column >> sequence.PlaneShiftX(plane)) + x;
            int y4 = (row >> sequence.PlaneShiftY(plane)) + y;
            int mode = prediction.Mode;
            bool hasResidual = ReadResidual(plane, x4, y4, blockWidth, blockHeight, skip, prediction.TransformMode, residual, inter, row, column, size);
            int pixelX = x4 * 4;
            int pixelY = y4 * 4;
            int stride = sequence.PlaneStride(plane);
            int offset = sequence.PlaneOffset(plane);
            int visibleWidth = Math.Min(size.Width, sequence.PlaneWidth(plane) - pixelX);
            int visibleHeight = Math.Min(size.Height, sequence.PlaneHeight(plane) - pixelY);
            int reconstructionWidth = Math.Min(size.Width, stride - pixelX);
            int reconstructionHeight = Math.Min(size.Height, sequence.PlaneStorageHeight(plane) - pixelY);
            ReadOnlySpan<T> colors = palette.Colors(plane);
            if (!colors.IsEmpty)
            {
                ReadOnlySpan<byte> colorMap = palette.Map(plane);
                for (int dy = 0; dy < reconstructionHeight; dy++)
                {
                    Span<T> target = output.Slice(offset + (pixelY + dy) * stride + pixelX, reconstructionWidth);
                    for (int dx = 0; dx < reconstructionWidth; dx++)
                    {
                        target[dx] = colors[colorMap[(y * 4 + dy) * (blockWidth * 4) + x * 4 + dx]];
                    }
                }
            }
            else if (!inter)
            {
                PredictIntra(plane, pixelX, pixelY, mode == 13 ? default : prediction, size.Width, size.Height, row, column);
                if (mode == 13)
                {
                    int alpha = plane switch
                    {
                        1 => chroma.AlphaU,
                        2 => chroma.AlphaV,
                        _ => throw new InvalidDataException("AV1 CFL prediction requires a chroma plane.")
                    };
                    PredictChromaFromLuma(plane, pixelX, pixelY, alpha, lumaEndX, lumaEndY, size.Width, size.Height);
                }
            }
            if (hasResidual)
            {
                int maximum = (1 << SampleBitDepth) - 1;
                for (int dy = 0; dy < reconstructionHeight; dy++)
                {
                    Span<T> target = output.Slice(offset + (pixelY + dy) * stride + pixelX, reconstructionWidth);
                    ReadOnlySpan<int> additions = residual.Slice(dy * size.Width, reconstructionWidth);
                    for (int dx = 0; dx < reconstructionWidth; dx++)
                    {
                        target[dx] = T.CreateTruncating(Math.Clamp(int.CreateTruncating(target[dx]) + additions[dx], 0, maximum));
                    }
                }
            }
            StoreFilterTransform(plane, x4, y4, size);
            byte decodedFlags = DecodedFlag;
            if (!inter && mode is >= 9 and <= 11) { decodedFlags |= SmoothFlag; }
            for (int dy = 0; dy < (visibleHeight >> 2); dy++)
            {
                int decodedOffset = sequence.DecodedPlaneOffset(plane) + (y4 + dy) * sequence.PlaneColumns(plane) + x4;
                decoded.Slice(decodedOffset, visibleWidth >> 2).Fill(decodedFlags);
            }
        }
    }
}
