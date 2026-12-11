// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    internal static class JpegPlanarSamples
    {
        internal static void Fill(VideoFrame input, Span<float> samples, int left, int top,
            int horizontal, int vertical, bool monochrome)
        {
            int offset = 0;
            for (int y = 0; y < vertical; y++)
            {
                for (int x = 0; x < horizontal; x++)
                {
                    FillBlock(input, 0, left + x * 8, top + y * 8, samples.Slice(offset, 64));
                    offset += 64;
                }
            }
            if (!monochrome)
            {
                FillBlock(input, 1, left / horizontal, top / vertical, samples.Slice(offset, 64));
                FillBlock(input, 2, left / horizontal, top / vertical, samples.Slice(offset + 64, 64));
            }
        }

        private static void FillBlock(VideoFrame input, int plane, int x, int y, Span<float> samples)
        {
            int lastRow = input.Planes[plane].Height - 1;
            Vector256<float> center = Vector256.Create(128f);
            for (int row = 0; row < 8; row++)
            {
                ReadOnlySpan<byte> source = input.GetRow(plane, Math.Min(y + row, lastRow));
                Span<float> destination = samples.Slice(row * 8, 8);
                if (Vector256.IsHardwareAccelerated && x <= source.Length - 8)
                {
                    Vector64<byte> bytes = Vector64.LoadUnsafe(ref MemoryMarshal.GetReference(source), (nuint)x);
                    Vector128<short> words = Vector128.WidenLower(bytes.ToVector128()).AsInt16();
                    Vector256<int> values = Vector256.WidenLower(words.ToVector256Unsafe());
                    (Vector256.ConvertToSingle(values) - center).StoreUnsafe(ref MemoryMarshal.GetReference(destination));
                }
                else
                {
                    for (int column = 0; column < 8; column++)
                    {
                        destination[column] = source[Math.Min(x + column, source.Length - 1)] - 128;
                    }
                }
            }
        }
    }
}
