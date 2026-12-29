// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Codecs.Hevc;
using Mediana.Images.Heif.Hevc;
using Mediana.Processing;

namespace Mediana.Images.Heif.Container
{
    internal static class FilteredColorRenderer
    {
        internal static void Render<T>(ReadOnlySpan<T> luma, int lumaStride, ReadOnlySpan<T> cb, int cbStride,
            ReadOnlySpan<T> cr, int crStride, ImageCrop crop, ChromaUpsampler upsampler, int maximum,
            ColorRowConverter<T> convert, Span<byte> pixels, CancellationToken cancellationToken)
            where T : unmanaged, IBinaryInteger<T>, IUnsignedNumber<T>
        {
            float[] workspace = DiscardingArrayPool<float>.Shared.Rent(upsampler.WorkspaceLength);
            T[]? rows = null;
            try
            {
                rows = DiscardingArrayPool<T>.Shared.Rent(checked(upsampler.OutputWidth * 2));
                Span<T> cbRow = rows.AsSpan(0, upsampler.OutputWidth);
                Span<T> crRow = rows.AsSpan(upsampler.OutputWidth, upsampler.OutputWidth);
                ColorPlaneLayout layout = new(crop.Width, 1, crop.Width, crop.Width, 1, 1);
                int outputStride = crop.Width * 4;
                for (int y = 0; y < crop.Height; y++)
                {
                    int sourceY = y + crop.Top;
                    upsampler.CopyRow(cb, cbStride, sourceY, cbRow, workspace, maximum, cancellationToken);
                    upsampler.CopyRow(cr, crStride, sourceY, crRow, workspace, maximum, cancellationToken);
                    ReadOnlySpan<T> yRow = luma.Slice(sourceY * lumaStride + crop.Left, crop.Width);
                    convert(yRow, cbRow.Slice(crop.Left, crop.Width), crRow.Slice(crop.Left, crop.Width), layout,
                        pixels.Slice(y * outputStride, outputStride));
                }
            }
            finally
            {
                if (rows is not null) { DiscardingArrayPool<T>.Shared.Return(rows); }
                DiscardingArrayPool<float>.Shared.Return(workspace);
            }
        }
    }
}
