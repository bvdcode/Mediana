// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.H264;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Xunit;

namespace Mediana.Tests
{
    public class H264CodedBlockFlagsTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void BorderAndInteriorMasksKeepAllThreePlanesIndependent(int chromaFormat)
        {
            bool tall = chromaFormat == 2;
            int chromaHeight = tall ? 16 : 8;
            uint occupied = 0;
            for (int plane = 0; plane < 3; plane++)
            {
                int width = plane == 0 ? 4 : 2;
                int height = plane == 0 ? 4 : chromaHeight / 4;
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        uint flag = At(plane, x, y);
                        Assert.Equal(0u, occupied & flag);
                        occupied |= flag;
                        int sampleX = (x + width) * 4;
                        int sampleY = (y + height) * 4;
                        Assert.Equal(flag, 1u << H264CodedBlockFlags.BlockIndex(plane, sampleX, sampleY, chromaHeight));
                        Assert.Equal(x == width - 1 ? At(plane, 0, y) : 0u, H264CodedBlockFlags.LeftBorder(flag));
                        Assert.Equal(y == height - 1 ? At(plane, x, 0) : 0u, H264CodedBlockFlags.TopBorder(flag, tall));
                        Assert.Equal(x + 1 < width ? At(plane, x + 1, y) : 0u, H264CodedBlockFlags.InteriorLeft(flag));
                        Assert.Equal(y + 1 < height ? At(plane, x, y + 1) : 0u, H264CodedBlockFlags.InteriorTop(flag, tall));
                    }
                }
            }
            Assert.Equal(tall ? uint.MaxValue : H264CodedBlockFlags.All, occupied);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void AdaptiveWindowMatchesIndividualCodedBlockContexts(int chromaFormat)
        {
            MediaBufferAllocator allocator = new(65536);
            H264SequenceParameterSet sequence = new()
            {
                WidthInMbs = 2,
                HeightInMapUnits = 2,
                MbAdaptiveFrameField = true,
                ChromaFormat = chromaFormat
            };
            for (int mask = 0; mask < 8; mask++)
            {
                using H264Picture picture = new(sequence, allocator, H264SliceKind.B);
                picture.Grid.SetFieldPair(0, false);
                picture.Grid.SetFieldPair(2, (mask & 1) != 0);
                picture.Grid.SetFieldPair(4, (mask & 2) != 0);
                picture.Grid.SetFieldPair(6, (mask & 4) != 0);
                CheckWindow(picture, allocator, 0, false);
                CheckWindow(picture, allocator, 4, true);
                CheckWindow(picture, allocator, 6, false);
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static void CheckWindow(H264Picture picture, MediaBufferAllocator allocator, int first, bool intra)
        {
            picture.FirstMacroblock = first;
            using H264CabacMacroblockState state = new(picture, allocator, first);
            byte[] storage = new byte[picture.Layout.MacroblockCount * sizeof(uint)];
            Span<uint> flags = MemoryMarshal.Cast<byte, uint>(storage.AsSpan());
            H264CabacBlockFlagWindow window = new(storage, picture.Sequence.ChromaFormat == 2);
            for (int address = 6; address < 8; address++)
            {
                int left = state.Left(address);
                int top = state.Top(address);
                bool field = picture.Grid.IsField(address);
                bool mixed = left >= 0 && picture.Grid.IsField(left) != field;
                for (int plane = 0; plane < 3; plane++)
                {
                    int width = 16 / picture.HorizontalScale(plane);
                    int height = 16 / picture.VerticalScale(plane);
                    Span<byte> counts = picture.Counts(plane);
                    foreach (int neighbour in new[] { 2, 3, 4, 5, 6 })
                    {
                        if (neighbour == address)
                        {
                            continue;
                        }
                        (int x, int y) = picture.Grid.Position(neighbour);
                        int originX = x / picture.HorizontalScale(plane);
                        int originY = y / picture.VerticalScale(plane);
                        for (int by = 0; by < height; by += 4)
                        {
                            for (int bx = 0; bx < width; bx += 4)
                            {
                                flags[neighbour] = At(plane, bx / 4, by / 4);
                                int index = picture.BlockIndex(plane, originX + bx, originY + by);
                                counts[index] = 1;
                                window.Begin(address, left, top, intra, mixed, field);
                                CheckBlocks(picture, window, plane, address, width, height, intra);
                                counts[index] = 0;
                                flags[neighbour] = 0;
                            }
                        }
                    }
                }
            }
        }

        private static void CheckBlocks(H264Picture picture, H264CabacBlockFlagWindow window, int plane,
            int address, int width, int height, bool intra)
        {
            (int originX, int originY) = picture.Grid.Position(address);
            for (int y = 0; y < height; y += 4)
            {
                for (int x = 0; x < width; x += 4)
                {
                    int px = originX / picture.HorizontalScale(plane) + x;
                    int py = originY / picture.VerticalScale(plane) + y;
                    int block = H264CodedBlockFlags.BlockIndex(plane, px, py, picture.ChromaMacroblockHeight);
                    Assert.Equal(picture.MappedCodedBlockContext(plane, px, py, intra), window.Context(block));
                }
            }
        }

        [Fact]
        public void MacroblockWindowUsesCurrentResidualsAndPublishesThemOnce()
        {
            byte[] storage = new byte[3 * sizeof(uint)];
            Span<uint> published = MemoryMarshal.Cast<byte, uint>(storage.AsSpan());
            H264CabacBlockFlagWindow window = new(storage);
            window.Begin(0, -1, -1, intra: true);
            Assert.Equal(3, window.Context(0));
            Assert.Equal(2, window.Context(1));
            Assert.Equal(1, window.Context(4));
            Assert.Equal(0, window.Context(5));

            window.Mark8x8(2);
            Assert.Equal(3, window.Context(3));
            Assert.Equal(2, window.Context(6));
            Assert.Equal(2, window.Context(10));
            Assert.Equal(0u, published[0]);
            window.Complete();
            Assert.Equal(0xCCu, published[0]);

            published[1] = H264CodedBlockFlags.All;
            window.Begin(2, 0, 1, intra: false);
            Assert.Equal(3, window.Context(0));
            Assert.Equal(1, window.Context(4));
            Assert.Equal(2, window.Context(16));
            window.Mark4x4(16);
            Assert.Equal(3, window.Context(17));
            Assert.Equal(2, window.Context(20));
            window.Complete();
            Assert.Equal(1u << 16, published[2]);
        }

        private static uint At(int plane, int x, int y) =>
            1u << (plane == 0 ? 4 * y + x : 16 + 2 * (plane - 1) + 4 * y + x);
    }
}
