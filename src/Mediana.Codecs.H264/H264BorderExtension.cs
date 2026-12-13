// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Mediana.Codecs.H264
{
    internal static class H264BorderExtension
    {
        public static void Copy(ReadOnlySpan<byte> samples, int stride, int rows, long x, long y,
            int width, int height, Span<byte> output) =>
            Copy(samples, stride, stride, rows, x, y, width, height, output);

        public static void Copy(VideoFrame input, int plane, int x, int y, int width, int height, Span<byte> output)
        {
            PlaneLayout layout = input.Planes[plane];
            ReadOnlySpan<byte> samples = input.Data.Span.Slice(layout.Offset, checked((int)(layout.EndOffset - layout.Offset)));
            Copy(samples, layout.Stride, layout.RowBytes, layout.Height, x, y, width, height, output);
        }

        internal static void Copy<TSample>(ReadOnlySpan<TSample> samples, int stride, int columns, int rows, long x, long y,
            int width, int height, Span<TSample> output) where TSample : unmanaged
        {
            if (x >= 0 && x <= columns - width && y >= 0 && y <= rows - height)
            {
                int sampleBytes = Unsafe.SizeOf<TSample>();
                int rowBytes = width * sampleBytes;
                ReadOnlySpan<byte> source = MemoryMarshal.AsBytes(samples[((int)y * stride + (int)x)..]);
                H264BlockRows.Copy(source, stride * sampleBytes, MemoryMarshal.AsBytes(output), rowBytes, rowBytes, height);
                return;
            }
            int left = -(int)Math.Clamp(x, -width, 0);
            int start = (int)Math.Clamp(x, 0, columns);
            int count = (int)Math.Clamp(columns - Math.Max(x, 0), 0, width - left);
            y = Math.Clamp(y, -height, rows - 1);
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<TSample> source = samples.Slice((int)Math.Clamp(y + row, 0, rows - 1) * stride, columns);
                Span<TSample> destination = output.Slice(row * width, width);
                destination[..left].Fill(source[0]);
                source.Slice(start, count).CopyTo(destination[left..]);
                destination[(left + count)..].Fill(source[^1]);
            }
        }
    }
}
