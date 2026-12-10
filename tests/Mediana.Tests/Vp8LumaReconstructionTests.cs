// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Vp8;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class Vp8LumaReconstructionTests
    {
        [Theory]
        [InlineData("motion")]
        [InlineData("odd")]
        [InlineData("split")]
        [InlineData("altref")]
        [InlineData("noise")]
        [InlineData("version1")]
        [InlineData("version2")]
        [InlineData("version3")]
        public async Task LumaOnlyMatchesFullReconstructionWithCodedChroma(string name)
        {
            byte[] ivf = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Vp8", name + ".ivf"));
            MediaBufferAllocator allocator = new(8 << 20);
            Vp8PictureDecoder color = new(allocator);
            Vp8PictureDecoder luma = new(allocator, reconstructChroma: false);
            try
            {
                int cursor = 32;
                int frameNumber = 0;
                Vp8PictureLayout layout = default;
                while (cursor < ivf.Length)
                {
                    int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(ivf.AsSpan(cursor)));
                    cursor += 12;
                    ReadOnlyMemory<byte> payload = ivf.AsMemory(cursor, length);
                    cursor += length;
                    Vp8UncompressedHeader tag = Vp8UncompressedHeader.Parse(payload.Span);
                    if (tag.KeyFrame)
                    {
                        layout = new(tag.Width, tag.Height);
                    }

                    using MediaBuffer full = color.Decode(payload, tag, layout, default);
                    using MediaBuffer reduced = luma.Decode(payload, tag, layout, default);
                    Assert.Equal(layout.LumaBytes, reduced.Memory.Length);
                    Assert.True(full.Memory.Span[..layout.LumaBytes].SequenceEqual(reduced.Memory.Span),
                        $"{name}, coded picture {frameNumber}");
                    frameNumber++;
                }
            }
            finally
            {
                luma.Reset();
                color.Reset();
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
