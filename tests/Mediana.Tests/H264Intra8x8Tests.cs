// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class H264Intra8x8Tests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void MacroblockEdgesMatchIndividualReadsInReconstructionOrder(bool adaptive, bool constrained)
        {
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 3,
                HeightInMapUnits = 2,
                MbAdaptiveFrameField = adaptive,
                FrameMbsOnly = !adaptive
            };
            MediaBufferAllocator allocator = new(256 * 1024);
            using H264Picture picture = new(sequence, allocator, H264SliceKind.P);
            Random random = new(237);
            random.NextBytes(picture.Plane(0));
            int count = picture.Layout.MacroblockCount;
            if (adaptive)
            {
                for (int pair = 0; pair < count; pair += 2)
                {
                    picture.Grid.SetFieldPair(pair, (pair & 2) != 0);
                }
            }
            for (int trial = 0; trial < 16; trial++)
            {
                picture.Modes.Fill(byte.MaxValue);
                for (int address = 0; address < count; address++)
                {
                    (int x, int y) = picture.Grid.Position(address);
                    picture.FirstMacroblock = trial < 8 ? 0 : address / 2 * 2;
                    if (adaptive && trial != 0)
                    {
                        for (int block = 0; block < picture.Modes.Length; block++)
                        {
                            picture.Modes[block] = random.Next(6) switch
                            {
                                0 => H264Picture.InterMode,
                                1 => byte.MaxValue,
                                _ => 2
                            };
                        }
                    }
                    picture.SetIntra16Modes(x, y);
                    VerifyBlocks(picture, x, y, constrained);
                }
            }
        }

        private static void VerifyBlocks(H264Picture picture, int x, int y, bool constrained)
        {
            H264Intra8x8 edges = new(picture, 0, x, y, constrained);
            Span<byte> above = stackalloc byte[16];
            Span<byte> beside = stackalloc byte[8];
            Span<byte> expected = stackalloc byte[64];
            Span<byte> actual = stackalloc byte[64];
            for (int index = 0; index < 4; index++)
            {
                int column = x + index % 2 * 8;
                int row = y + index / 2 * 8;
                (bool top, bool left, byte? corner) = picture.ReadLumaNeighbours(column, row, 8, above, beside, constrained);
                for (int mode = 0; mode < 9; mode++)
                {
                    if (!H264IntraPrediction.IsLumaModeAvailable(mode, top, left, corner.HasValue))
                    {
                        continue;
                    }
                    H264IntraPrediction.Luma8x8(mode, top ? above : [], left ? beside : [], corner, expected);
                    edges.Predict(index, mode, actual);
                    Assert.Equal<byte>(expected, actual);
                }
                picture.CompleteIntra8x8(0, column, row, true);
            }
        }
    }
}
