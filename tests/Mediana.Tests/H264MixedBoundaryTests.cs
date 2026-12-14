// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264MixedBoundaryTests
    {
        [Theory]
        [InlineData(1, 8)]
        [InlineData(1, 10)]
        [InlineData(2, 8)]
        [InlineData(2, 10)]
        [InlineData(3, 8)]
        [InlineData(3, 14)]
        public void FilterUsesTheCorrectPairMemberAndCurrentSliceThreshold(int chroma, int depth)
        {
            foreach (bool vertical in new[] { false, true })
            {
                foreach (bool field in new[] { false, true })
                {
                    VerifyBoundary(chroma, depth, vertical, field, false);
                    VerifyBoundary(chroma, depth, vertical, field, true);
                }
            }
        }

        private static void VerifyBoundary(int chroma, int depth, bool vertical, bool field, bool isolate)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = vertical ? 2 : 1,
                HeightInMapUnits = vertical ? 1 : 2,
                MbAdaptiveFrameField = true,
                ChromaFormat = chroma,
                LumaBitDepth = depth,
                ChromaBitDepth = depth
            };
            H264PictureParameterSet parameters = new(0, 0, false, false, 26, 0, 0, true, false, false, false, 1, 1, false, 0);
            H264SliceHeader first = new(sequence, parameters) { AlphaOffset = 12, BetaOffset = 12 };
            H264SliceHeader second = new(sequence, parameters) { FirstMacroblock = 2, DeblockingIdc = isolate ? 2 : 0 };
            H264SliceRegion[] slices = [new(first, 2), new(second, 4)];
            MediaBufferAllocator allocator = new(1 << 18);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.I);
            using H264SliceMap map = H264SliceMap.Create(slices, allocator, default);
            picture.SliceMap = map;
            picture.Grid.SetFieldPair(0, !field);
            picture.Grid.SetFieldPair(2, field);
            picture.Modes.Fill(2);
            picture.Quantizers.Fill((byte)picture.LumaQuantizer.FromSyntax(20));
            int split = !vertical && field ? 2 : 0;
            picture.Quantizers[split] = (byte)picture.LumaQuantizer.FromSyntax(0);
            picture.Quantizers[split + 1] = (byte)picture.LumaQuantizer.FromSyntax(36);
            for (int plane = 0; plane < picture.PlaneCount; plane++)
            {
                Fill(picture, plane, vertical);
            }

            H264Deblocking.Apply(picture, slices, default);
            for (int plane = 0; plane < picture.PlaneCount; plane++)
            {
                int width = 16 / picture.HorizontalScale(plane);
                int height = 16 / picture.VerticalScale(plane);
                int stride = picture.Stride(plane);
                int samples = vertical ? 2 * height : 2 * width;
                ReadOnlySpan<byte> pixels = picture.Plane(plane);
                for (int sample = 0; sample < samples; sample++)
                {
                    int position = vertical ? sample * stride + width - 1
                        : (2 * height - 2 + sample / width) * stride + sample % width;
                    bool secondMember = vertical && !field ? (sample & 1) != 0 : sample >= samples / 2;
                    int value = picture.SampleBytes == 1 ? pixels[position] : MemoryMarshal.Cast<byte, ushort>(pixels)[position];
                    Assert.Equal(secondMember && !isolate ? 101 : 100, value);
                }
            }
        }

        private static void Fill(H264Picture picture, int plane, bool vertical)
        {
            int stride = picture.Stride(plane);
            int height = picture.Height / picture.VerticalScale(plane);
            Span<byte> pixels = picture.Plane(plane);
            for (int index = 0; index < height * stride; index++)
            {
                bool previous = vertical ? index % stride < stride / 2 : index / stride < height / 2;
                byte value = previous ? (byte)100 : (byte)102;
                if (picture.SampleBytes == 1)
                {
                    pixels[index] = value;
                }
                else
                {
                    MemoryMarshal.Cast<byte, ushort>(pixels)[index] = value;
                }
            }
        }
    }
}
