// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal readonly ref struct H264SourcePicture(VideoFrame frame)
    {
        private readonly ReadOnlySpan<byte> pixels = frame.Data.Span;
        private readonly PlaneLayout luma = frame.Planes[0];
        private readonly PlaneLayout blue = frame.Planes[1];
        private readonly PlaneLayout red = frame.Planes[2];

        public void Read(int x, int y, Span<byte> destination)
        {
            Copy<Vector128<byte>>(luma, x, y, destination[..256]);
            Copy<ulong>(blue, x / 2, y / 2, destination.Slice(256, 64));
            Copy<ulong>(red, x / 2, y / 2, destination.Slice(320, 64));
        }

        public int MatchingBlocks(int plane, int x, int y, int size, int blocks, ReadOnlySpan<byte> prior, int priorStride)
        {
            PlaneLayout layout = plane switch { 0 => luma, 1 => blue, 2 => red, _ => throw new ArgumentOutOfRangeException(nameof(plane)) };
            int rows = Math.Min(size, layout.Height - y);
            int visible = layout.RowBytes - x;
            for (int row = 0; row < rows && blocks > 0; row++)
            {
                int length = Math.Min(visible, blocks * size);
                ReadOnlySpan<byte> current = pixels.Slice(layout.Offset + (y + row) * layout.Stride + x, length);
                int prefix = current.CommonPrefixLength(prior.Slice(row * priorStride, length));
                if (prefix < length) { blocks = prefix / size; }
            }
            return blocks;
        }

        public int MatchingStationaryRun(H264Picture reference, int x, int y, H264SkipResidualBounds bounds, ReadOnlySpan<sbyte> offsets = default, int address = 0, int sliceQp = 0)
        {
            int blocks = (luma.RowBytes - x) / 16;
            if (blocks <= 0 || y > luma.Height - 16)
            {
                return 0;
            }
            int chromaY = y / 2;
            int lumaRow = luma.Offset + y * luma.Stride;
            int blueRow = blue.Offset + chromaY * blue.Stride;
            int redRow = red.Offset + chromaY * red.Stride;
            int referenceLumaStride = reference.Width;
            int referenceChromaStride = referenceLumaStride / 2;
            int referenceChromaStart = chromaY * referenceChromaStride;
            ReadOnlySpan<byte> referenceLuma = reference.ReadPlane(0)[(y * referenceLumaStride)..];
            ReadOnlySpan<byte> referenceBlue = reference.ReadPlane(1)[referenceChromaStart..];
            ReadOnlySpan<byte> referenceRed = reference.ReadPlane(2)[referenceChromaStart..];
            int match = 0;
            for (; match < blocks; match++)
            {
                int lumaX = x + match * 16;
                int chromaX = lumaX / 2;
                H264SkipResidualBounds localBounds = offsets.IsEmpty ? bounds :
                    H264ForwardTransform.GetSkipBounds(Math.Clamp(sliceQp + offsets[address + match], 0, 51));
                if (!localBounds.MatchesLuma(pixels[(lumaRow + lumaX)..], luma.Stride, referenceLuma[lumaX..], referenceLumaStride) ||
                    !localBounds.MatchesChroma(pixels[(blueRow + chromaX)..], blue.Stride, pixels[(redRow + chromaX)..], red.Stride,
                        referenceBlue[chromaX..], referenceRed[chromaX..], referenceChromaStride))
                {
                    break;
                }
            }
            return match;
        }

        private void Copy<TRow>(PlaneLayout plane, int x, int y, Span<byte> destination) where TRow : unmanaged
        {
            int size = Unsafe.SizeOf<TRow>();
            if (x >= 0 && x <= plane.RowBytes - size && y >= 0 && y <= plane.Height - size)
            {
                int start = plane.Offset + y * plane.Stride + x;
                ReadOnlySpan<byte> source = pixels.Slice(start, (size - 1) * plane.Stride + size);
                Span<TRow> rows = MemoryMarshal.Cast<byte, TRow>(destination);
                for (int row = 0; row < size; row++)
                {
                    rows[row] = MemoryMarshal.Read<TRow>(source[(row * plane.Stride)..]);
                }
                return;
            }
            H264BorderExtension.Copy(pixels[plane.Offset..], plane.Stride, plane.RowBytes, plane.Height, x, y, size, size, destination);
        }
    }
}
