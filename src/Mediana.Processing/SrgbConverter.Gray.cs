// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    public static partial class SrgbConverter
    {
        private static VideoFrame ApplyGray<TSample, TTransform>(VideoFrame input, ColorRange range, int depth, NearestNeighborMap map,
            SampleAspectRatio? aspectRatio, MediaBufferAllocator allocator, TTransform transform, CancellationToken cancellationToken)
            where TSample : unmanaged, IBinaryInteger<TSample> where TTransform : struct, IRgbPixelTransform
        {
            YuvSampleRange samples = YuvSampleRange.Create(range, depth);
            double inverseScale = 1 / samples.LumaScale;
            VideoFormat format = new(map.OutputWidth, map.OutputHeight, VideoPixelFormat.Rgba32, SrgbColor, aspectRatio, null,
                VideoScanGeometry.Map(input.Format.ScanMode, map), VideoScanGeometry.FullFrameHeight(input.Format, map.OutputHeight));
            PlaneLayout[] planes = format.CreateTightLayout();
            PlaneLayout destination = planes[0];
            using WritableMediaBuffer writable = allocator.Allocate(checked((int)destination.EndOffset));
            int cachedRow = -1;
            ReadOnlySpan<TSample> source = default;
            for (int y = 0; y < map.OutputHeight; y++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<byte> row = writable.Span.Slice(y * destination.Stride, destination.RowBytes);
                for (int x = 0; x < map.OutputWidth; x++)
                {
                    if ((x & 255) == 0) { cancellationToken.ThrowIfCancellationRequested(); }
                    int sourceY = map.SourceY(x, y);
                    if (sourceY != cachedRow)
                    {
                        source = MemoryMarshal.Cast<byte, TSample>(input.GetRow(0, sourceY));
                        cachedRow = sourceY;
                    }
                    double value = (double.CreateChecked(source[map.SourceX(x, y)]) - samples.LumaOffset) * inverseScale;
                    transform.Write(row.Slice(x * 4, 4), value, value, value, 255);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            using MediaBuffer buffer = writable.Publish();
            return new(format, buffer, planes, input.Timestamp, input.Duration, input.Presentation);
        }
    }
}
