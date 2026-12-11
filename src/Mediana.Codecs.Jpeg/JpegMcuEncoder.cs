// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegMcuEncoder(JpegOutput output, int horizontal, int vertical, bool monochrome,
        bool planarInput, JpegBackgroundColor? background)
    {
        private static readonly byte[] TransposedScan = CreateTransposedScan();
        private int previousY;
        private int previousCb;
        private int previousCr;

        internal void Reset() => previousY = previousCb = previousCr = 0;

        internal void Write(VideoFrame input, int left, int top, ReadOnlySpan<float> quantization)
        {
            Span<float> samples = stackalloc float[384];
            int lumaBlocks = horizontal * vertical;
            Span<float> cb = samples.Slice(lumaBlocks * 64, 64);
            Span<float> cr = samples.Slice((lumaBlocks + 1) * 64, 64);
            if (planarInput)
            {
                JpegPlanarSamples.Fill(input, samples, left, top, horizontal, vertical, monochrome);
            }
            else
            {
                JpegSampleConverter.Fill(input, samples, left, top, horizontal, vertical, monochrome, background);
            }
            for (int block = 0; block < lumaBlocks; block++)
            {
                previousY = WriteBlock(samples.Slice(block * 64, 64), quantization[..64], previousY, JpegEncodingTables.LumaDc, JpegEncodingTables.LumaAc);
            }
            if (!monochrome)
            {
                previousCb = WriteBlock(cb, quantization[64..], previousCb, JpegEncodingTables.ChromaDc, JpegEncodingTables.ChromaAc);
                previousCr = WriteBlock(cr, quantization[64..], previousCr, JpegEncodingTables.ChromaDc, JpegEncodingTables.ChromaAc);
            }
        }

        private int WriteBlock(ReadOnlySpan<float> samples, ReadOnlySpan<float> quantization, int previousDc,
            ReadOnlySpan<uint> dcTable, ReadOnlySpan<uint> acTable)
        {
            Span<int> coefficients = stackalloc int[64];
            JpegForwardTransform.QuantizeTransposed(samples, quantization, coefficients);
            int dc = coefficients[0];
            int delta = dc - previousDc;
            int category = Category(delta);
            Symbol(dcTable[category], delta, category);
            int zeros = 0;
            ReadOnlySpan<byte> scan = TransposedScan;
            for (int i = 1; i < scan.Length; i++)
            {
                int value = coefficients[scan[i]];
                if (value == 0) { zeros++; continue; }
                while (zeros >= 16) { Huffman(acTable[240]); zeros -= 16; }
                category = Category(value);
                Symbol(acTable[(zeros << 4) | category], value, category);
                zeros = 0;
            }
            if (zeros != 0) { Huffman(acTable[0]); }
            return dc;
        }

        private static byte[] CreateTransposedScan()
        {
            ReadOnlySpan<byte> scan = JpegTransform.Zigzag;
            byte[] result = new byte[scan.Length];
            for (int index = 0; index < result.Length; index++)
            {
                int position = scan[index];
                result[index] = (byte)((position & 7) * 8 + position / 8);
            }
            return result;
        }

        private static int Category(int value) => value == 0 ? 0 : BitOperations.Log2((uint)Math.Abs(value)) + 1;
        private void Huffman(uint entry) => output.Bits(entry & 65535, (int)(entry >> 16));
        private void Symbol(uint entry, int value, int length)
        {
            uint amplitude = unchecked((uint)(value < 0 ? value - 1 : value)) & ((1u << length) - 1);
            output.Bits(((entry & 65535) << length) | amplitude, (int)(entry >> 16) + length);
        }
    }
}
