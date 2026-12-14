// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264Intra4x4Tests
    {
        private const int OriginX = 48;
        private const int FirstAddress = 4;

        [Theory]
        [InlineData(false, 8)]
        [InlineData(true, 8)]
        [InlineData(false, 10)]
        [InlineData(true, 14)]
        public void AdaptivePairsUseLogicalBlockOrderAndPhysicalSamplePitch(bool field, int depth)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 5,
                HeightInMapUnits = 1,
                MbAdaptiveFrameField = true,
                ChromaFormat = 0,
                LumaBitDepth = depth,
                ChromaBitDepth = depth
            };
            H264PictureParameterSet parameters = new(0, 0, false, false, 26, 0, 0, true, false, false, false, 1, 1, false, 0);
            H264SliceHeader header = new(sequence, parameters) { FirstMacroblock = FirstAddress };
            MediaBufferAllocator allocator = new(1 << 18);
            for (int mode = 0; mode <= 8; mode++)
            {
                using H264Picture actual = Create(sequence, allocator, field, mode);
                using H264Picture expected = Create(sequence, allocator, field, mode);
                H264BitReader bits = new([]);
                for (int y = 0; y < 32; y += 16)
                {
                    PredictBlocks(expected, y);
                    H264IntraReconstruction.Read(ref bits, new H264CavlcResidualReader(actual),
                        actual, header, OriginX, y, 0, 0, 0, 26);
                }
                Assert.True(actual.ReadPlane(0).SequenceEqual(expected.ReadPlane(0)));
                Assert.True(actual.Modes.SequenceEqual(expected.Modes));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static H264Picture Create(H264SequenceParameterSet sequence, MediaBufferAllocator allocator, bool field, int mode)
        {
            H264Picture picture = new(sequence, allocator, H264SliceKind.I) { FirstMacroblock = FirstAddress };
            picture.Grid.SetFieldPair(FirstAddress, !field);
            picture.Grid.SetFieldPair(FirstAddress + 2, field);
            picture.Modes.Fill(2);
            Span<byte> pixels = picture.Plane(0);
            pixels.Clear();
            for (int row = 0; row < 32; row++)
            {
                int index = row * picture.Width + OriginX - 1;
                if (picture.SampleBytes == 1)
                {
                    pixels[index] = (byte)(row * 7);
                }
                else
                {
                    MemoryMarshal.Cast<byte, ushort>(pixels)[index] = (ushort)(row * 31);
                }
            }
            for (int y = 0; y < 32; y += 4)
            {
                for (int x = 0; x < 16; x += 4)
                {
                    picture.SetLumaMode(OriginX + x, y, x == 0 || y % 16 == 0 ? 1 : mode);
                }
            }
            return picture;
        }

        private static void PredictBlocks(H264Picture picture, int originY)
        {
            Span<byte> prediction = stackalloc byte[16 * picture.SampleBytes];
            for (int index = 0; index < 16; index++)
            {
                (int x, int y) = H264Picture.LumaBlockPosition(index);
                x += OriginX;
                y += originY;
                int mode = picture.Modes[picture.BlockIndex(0, x, y)] & 127;
                picture.PredictLuma4x4(x, y, mode, prediction);
                picture.WriteZeroResidualBlock(0, x, y, 4, prediction, 4);
            }
        }
    }
}
