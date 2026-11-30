// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Bmp;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Imaging;

namespace Mediana.Tests
{
    public class EmfImageDecoderTests
    {
        [Fact]
        public async Task RegisteredDecoderReadsBottomUpBitmapAndIgnoresReservedByte()
        {
            byte[] emf = BitmapMetafile();
            EmfImageDecoder decoder = new();
            Assert.True(decoder.CanDecode(emf.AsSpan(0, decoder.ProbeLength)));
            ImageInfo info = await decoder.ReadInfoAsync(emf);
            Assert.Equal("emf", info.FormatId);
            Assert.Equal((2, 2), ((int)info.Width, (int)info.Height));
            using VideoFrame image = await ImageResources.DefaultDecoders.DecodeAsync(emf, new(), new(16));
            Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255 }, image.Data.ToArray());
        }

        [Fact]
        public void ValidatesBitmapExtentAndRejectsUnimplementedRasterOps()
        {
            byte[] emf = BitmapMetafile();
            EmfImageDecoder decoder = new();
            MediaBufferAllocator budget = new(16);
            Write(emf, 108 + 60, 8);
            Assert.Throws<InvalidDataException>(() => decoder.Decode(emf, new(), budget));
            Write(emf, 108 + 60, 16);
            Write(emf, 108 + 68, 0x00550009);
            Assert.Throws<NotSupportedException>(() => decoder.Decode(emf, new(), budget));
            Assert.Equal(0, budget.AllocatedBytes);
        }

        private static byte[] BitmapMetafile()
        {
            const int header = 108, dib = 80, pixels = 120, end = 136, eof = 20;
            byte[] data = new byte[header + end + eof];
            Write(data, 0, 1);
            Write(data, 4, header);
            Write(data, 16, 1);
            Write(data, 20, 1);
            " EMF"u8.CopyTo(data.AsSpan(40));
            Write(data, 44, 0x10000);
            Write(data, 48, data.Length);
            Write(data, 52, 3);
            int[] fields = [81, end, 0, 0, 1, 1, 0, 0, 0, 0, 2, 2, dib, 40, pixels, 16, 0, 0x00cc0020, 2, 2];
            for (int i = 0; i < fields.Length; i++) { Write(data, header + i * 4, fields[i]); }
            Write(data, header + dib, 40);
            Write(data, header + dib + 4, 2);
            Write(data, header + dib + 8, 2);
            Write(data, header + dib + 12, 32 << 16 | 1);
            Write(data, header + dib + 20, 16);
            ReadOnlySpan<byte> bgra = [255, 0, 0, 17, 255, 255, 255, 0, 0, 0, 255, 245, 0, 255, 0, 91];
            bgra.CopyTo(data.AsSpan(header + pixels));
            Write(data, header + end, 14);
            Write(data, header + end + 4, eof);
            Write(data, header + end + 16, eof);
            return data;
        }

        private static void Write(Span<byte> data, int offset, int value) =>
            BinaryPrimitives.WriteInt32LittleEndian(data[offset..], value);
    }
}
