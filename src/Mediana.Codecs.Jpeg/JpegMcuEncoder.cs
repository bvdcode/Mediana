// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegMcuEncoder(int horizontal, int vertical, bool monochrome,
        bool planarInput, JpegBackgroundColor? background)
    {
        private static readonly byte[] TransposedScan = CreateTransposedScan();
        private int previousY;
        private int previousCb;
        private int previousCr;

        internal void Reset() => previousY = previousCb = previousCr = 0;

        internal void Write<TSink>(VideoFrame input, int left, int top, ReadOnlySpan<float> quantization, TSink sink)
            where TSink : struct, IJpegEntropySink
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
                previousY = WriteBlock(samples.Slice(block * 64, 64), quantization[..64], previousY,
                    0, JpegEncodingTables.LumaDc, JpegEncodingTables.LumaAc, sink);
            }
            if (!monochrome)
            {
                previousCb = WriteBlock(cb, quantization[64..], previousCb,
                    2, JpegEncodingTables.ChromaDc, JpegEncodingTables.ChromaAc, sink);
                previousCr = WriteBlock(cr, quantization[64..], previousCr,
                    2, JpegEncodingTables.ChromaDc, JpegEncodingTables.ChromaAc, sink);
            }
        }

        private static int WriteBlock<TSink>(ReadOnlySpan<float> samples, ReadOnlySpan<float> quantization, int previousDc,
            int dcSlot, ReadOnlySpan<uint> dcTable, ReadOnlySpan<uint> acTable, TSink sink)
            where TSink : struct, IJpegEntropySink
        {
            Span<int> coefficients = stackalloc int[64];
            JpegForwardTransform.QuantizeTransposed(samples, quantization, coefficients);
            int dc = coefficients[0];
            int delta = dc - previousDc;
            int category = Category(delta);
            sink.Write(dcSlot, dcTable, category, delta, category);
            int acSlot = dcSlot + 1;
            int zeros = 0;
            ReadOnlySpan<byte> scan = TransposedScan;
            for (int i = 1; i < scan.Length; i++)
            {
                int value = coefficients[scan[i]];
                if (value == 0) { zeros++; continue; }
                while (zeros >= 16)
                {
                    sink.Write(acSlot, acTable, 240, 0, 0);
                    zeros -= 16;
                }
                category = Category(value);
                sink.Write(acSlot, acTable, (zeros << 4) | category, value, category);
                zeros = 0;
            }
            if (zeros != 0) { sink.Write(acSlot, acTable, 0, 0, 0); }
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
    }
}
