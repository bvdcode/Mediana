// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Mediana.Core.Video;

namespace Mediana.Codecs.ProRes
{
    internal class ProResSliceEncoding
    {
        private const int BlockSide = 8;
        private const int BlockSamples = BlockSide * BlockSide;
        private const int HeaderSize = 6;
        private const int Midpoint = 512;
        private const int MaximumSample = 1023;
        private static readonly byte[] Scan = CreateScan();
        private readonly float[] reciprocals = new float[BlockSamples];
        private readonly byte quantizationIndex;

        internal ProResSliceEncoding(int quantizationIndex)
        {
            this.quantizationIndex = checked((byte)quantizationIndex);
            reciprocals.AsSpan().Fill(1f / ProResSliceLayout.QuantizationScale(quantizationIndex));
        }

        internal int Encode(VideoFrame frame, int x, int y, int macroblocks, Span<byte> slice)
        {
            Span<int> coefficients = stackalloc int[4 * ProResSliceLayout.MaximumSliceWidth * BlockSamples];
            ReadOnlySpan<byte> pixels = frame.Data.Span;
            int luma = EncodePlane(pixels, frame.Planes[0], x, y, macroblocks, 4, coefficients, slice[HeaderSize..]);
            int cb = EncodePlane(pixels, frame.Planes[1], x / 2, y, macroblocks, 2, coefficients, slice[(HeaderSize + luma)..]);
            int cr = EncodePlane(pixels, frame.Planes[2], x / 2, y, macroblocks, 2, coefficients, slice[(HeaderSize + luma + cb)..]);
            slice[0] = HeaderSize << 3;
            slice[1] = quantizationIndex;
            BinaryPrimitives.WriteUInt16BigEndian(slice[2..], checked((ushort)luma));
            BinaryPrimitives.WriteUInt16BigEndian(slice[4..], checked((ushort)cb));
            return HeaderSize + luma + cb + cr;
        }

        private int EncodePlane(ReadOnlySpan<byte> pixels, PlaneLayout layout, int x, int y, int macroblocks,
            int blocksPerMacroblock, Span<int> coefficients, Span<byte> destination)
        {
            int blocks = macroblocks * blocksPerMacroblock;
            int horizontalBlocks = blocksPerMacroblock / 2;
            Span<float> samples = stackalloc float[BlockSamples];
            Span<int> transformed = stackalloc int[BlockSamples];
            for (int block = 0; block < blocks; block++)
            {
                int within = block % blocksPerMacroblock;
                int blockX = x + (block / blocksPerMacroblock * horizontalBlocks + within % horizontalBlocks) * BlockSide;
                int blockY = y + within / horizontalBlocks * BlockSide;
                LoadSamples(pixels, layout, blockX, blockY, samples);
                Dct8x8.QuantizeTransposed(samples, reciprocals, transformed);
                for (int coefficient = 0; coefficient < BlockSamples; coefficient++)
                {
                    coefficients[Scan[coefficient] * blocks + block] = transformed[coefficient];
                }
            }
            return ProResCoefficients.Write(destination, coefficients[..(blocks * BlockSamples)], blocks);
        }

        private static void LoadSamples(ReadOnlySpan<byte> pixels, PlaneLayout layout, int x, int y, Span<float> samples)
        {
            int lastColumn = layout.RowBytes / sizeof(ushort) - 1;
            int lastRow = layout.Height - 1;
            if (Vector256.IsHardwareAccelerated && x <= lastColumn - (BlockSide - 1) && y <= lastRow - (BlockSide - 1))
            {
                LoadInterior(pixels, layout, x, y, samples);
                return;
            }
            for (int row = 0; row < BlockSide; row++)
            {
                int position = layout.Offset + Math.Min(y + row, lastRow) * layout.Stride;
                ReadOnlySpan<ushort> source = MemoryMarshal.Cast<byte, ushort>(pixels.Slice(position, layout.RowBytes));
                for (int column = 0; column < BlockSide; column++)
                {
                    ushort value = source[Math.Min(x + column, lastColumn)];
                    if (value > MaximumSample)
                    {
                        throw new InvalidDataException("A ProRes input sample exceeds ten bits.");
                    }
                    samples[row * BlockSide + column] = value - Midpoint;
                }
            }
        }

        private static void LoadInterior(ReadOnlySpan<byte> pixels, PlaneLayout layout, int x, int y, Span<float> samples)
        {
            ref byte start = ref MemoryMarshal.GetReference(pixels);
            ref float target = ref MemoryMarshal.GetReference(samples);
            int offset = layout.Offset + y * layout.Stride + x * sizeof(ushort);
            Vector128<ushort> maximum = Vector128.Create((ushort)MaximumSample);
            Vector256<float> midpoint = Vector256.Create((float)Midpoint);
            for (int row = 0; row < BlockSide; row++)
            {
                ref ushort source = ref Unsafe.As<byte, ushort>(ref Unsafe.Add(ref start, offset));
                Vector128<ushort> packed = Vector128.LoadUnsafe(ref source);
                if (Vector128.GreaterThanAny(packed, maximum))
                {
                    throw new InvalidDataException("A ProRes input sample exceeds ten bits.");
                }
                (Vector128<uint> lower, Vector128<uint> upper) = Vector128.Widen(packed);
                Vector256<float> centered = Vector256.ConvertToSingle(Vector256.Create(lower, upper).AsInt32()) - midpoint;
                centered.StoreUnsafe(ref target, (nuint)(row * BlockSide));
                offset += layout.Stride;
            }
        }

        private static byte[] CreateScan()
        {
            ReadOnlySpan<byte> raster = ProResInverseTransform.ProgressiveScan;
            byte[] scan = new byte[BlockSamples];
            for (int index = 0; index < BlockSamples; index++)
            {
                scan[index] = raster[(index % BlockSide) * BlockSide + index / BlockSide];
            }
            return scan;
        }
    }
}
