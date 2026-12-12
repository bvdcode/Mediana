// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Ffv1
{
    internal class Ffv1EncodingConfiguration
    {
        private const int Version = 3;
        private const int StableMicroVersion = 4;
        private const int DefaultRangeCoder = 1;
        private const int YuvColorSpace = 0;
        private const int ContextModelCount = 1;
        private const int Crc32ErrorDetection = 1;
        private const int IntraOnly = 1;
        private const int MaximumAxisSlices = 32;
        private const int TargetSliceWidth = 1024;
        private const int TargetSliceHeight = 512;
        private static readonly int[] GradientRuns = [1, 1, 2, 3, 7, 114];
        private static readonly int[] FlatRuns = [128];
        public static Ffv1Quantizer Quantizer { get; } = CreateQuantizer();

        public Ffv1EncodingConfiguration(VideoFormat format)
        {
            (HorizontalSubsampling, VerticalSubsampling) = format.PixelFormat switch
            {
                VideoPixelFormat pixel when pixel == VideoPixelFormat.Yuv420P8 => (2, 2),
                VideoPixelFormat pixel when pixel == VideoPixelFormat.Yuv422P8 => (2, 1),
                VideoPixelFormat pixel when pixel == VideoPixelFormat.Yuv444P8 => (1, 1),
                VideoPixelFormat pixel when pixel == VideoPixelFormat.Yuv411P8 => (4, 1),
                _ => throw new NotSupportedException("FFV1 encoding requires 8-bit planar YUV 4:2:0, 4:2:2, 4:4:4 or 4:1:1.")
            };
            Columns = GetSliceCount(format.Width, HorizontalSubsampling, TargetSliceWidth);
            Rows = GetSliceCount(format.Height, VerticalSubsampling, TargetSliceHeight);
        }

        public int HorizontalSubsampling { get; }
        public int VerticalSubsampling { get; }
        public int Columns { get; }
        public int Rows { get; }

        public byte[] WriteRecord(MediaBufferAllocator allocator)
        {
            using MediaBufferBuilder output = new(allocator);
            Ffv1RangeWriter range = new(output, 64);
            Span<byte> states = stackalloc byte[Ffv1FrameModel.StateBytes];
            states.Fill(128);
            range.WriteSymbol(states, Version);
            range.WriteSymbol(states, StableMicroVersion);
            range.WriteSymbol(states, DefaultRangeCoder);
            range.WriteSymbol(states, YuvColorSpace);
            range.WriteSymbol(states, 8);
            range.WriteBit(ref states[0], true); // Chroma planes.
            range.WriteSymbol(states, BitOperations.Log2((uint)HorizontalSubsampling));
            range.WriteSymbol(states, BitOperations.Log2((uint)VerticalSubsampling));
            range.WriteBit(ref states[0], false); // Extra plane.
            range.WriteSymbol(states, Columns - 1);
            range.WriteSymbol(states, Rows - 1);
            range.WriteSymbol(states, ContextModelCount);
            WriteQuantizer(ref range);
            range.WriteBit(ref states[0], false); // Default initial context states.
            range.WriteSymbol(states, Crc32ErrorDetection);
            range.WriteSymbol(states, IntraOnly);
            range.Finish(sentinel: false);
            int length = output.Length;
            output.Append(sizeof(uint), 64);
            BinaryPrimitives.WriteUInt32BigEndian(output.Written[length..], NonReflectedIeeeCrc32.Compute(output.Written[..length]));
            return output.Written.ToArray();
        }

        private static void WriteQuantizer(ref Ffv1RangeWriter writer)
        {
            Span<byte> probability = stackalloc byte[Ffv1FrameModel.StateBytes];
            for (int table = 0; table < 5; table++)
            {
                probability.Fill(128);
                foreach (int run in GetRuns(table))
                {
                    writer.WriteSymbol(probability, run - 1);
                }
            }
        }

        private static Ffv1Quantizer CreateQuantizer()
        {
            short[] values = new short[5 * 256];
            int scale = 1;
            for (int table = 0; table < 5; table++)
            {
                ReadOnlySpan<int> runs = GetRuns(table);
                Span<short> quantizer = values.AsSpan(table * 256, 256);
                int position = 0;
                for (int index = 0; index < runs.Length; index++)
                {
                    quantizer.Slice(position, runs[index]).Fill((short)(index * scale));
                    position += runs[index];
                }
                for (int index = 1; index <= 128; index++)
                {
                    quantizer[256 - index] = (short)-quantizer[Math.Min(index, 127)];
                }
                scale *= 2 * runs.Length - 1;
            }
            return new(values, (scale + 1) / 2);
        }

        private static ReadOnlySpan<int> GetRuns(int table) => table < 3 ? GradientRuns : FlatRuns;

        private static int GetSliceCount(int extent, int subsampling, int targetExtent)
        {
            int count = (int)Math.Min(MaximumAxisSlices, ((long)extent + targetExtent - 1) / targetExtent);
            if (subsampling == 1)
            {
                return count;
            }
            for (int candidate = count; candidate > 1; candidate--)
            {
                // Floor-scaled interior slice edges must lie on the chroma sample grid.
                if (extent / candidate % subsampling == 0 && extent % candidate <= 1)
                {
                    return candidate;
                }
            }
            return 1;
        }
    }
}
