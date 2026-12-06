// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using Mediana.Codecs.Mpeg2;
using Mediana.Containers.MpegTs;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Mpeg2ChromaTests
    {
        [Fact]
        public async Task Progressive422DecodesAllPlanesInPresentationOrder()
        {
            const int Width = 64, Height = 48, FrameCount = 8;
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MpegTsReaderFactory())
                .AddVideoDecoder(new Mpeg2DecoderFactory()).Build();
            string folder = Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(folder, "mpeg2-422.ts")));
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            await using FileStream reference = File.OpenRead(Path.Combine(folder, "mpeg2-422.yuv.gz"));
            await using GZipStream pixels = new(reference, CompressionMode.Decompress);
            byte[] expected = new byte[Width * Height * 2];
            for (int index = 0; index < FrameCount; index++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(VideoPixelFormat.Yuv422P8, frame.Format.PixelFormat);
                Assert.Equal(new MediaTimestamp(129600 + index * 3600, new(1, 90000)), frame.Timestamp);
                await pixels.ReadExactlyAsync(expected);
                Assert.InRange(MaximumSampleError(frame, expected), 0, 3);
            }
            Assert.Null(await session.ReadFrameAsync());
            Assert.Equal(0, await pixels.ReadAsync(expected.AsMemory(0, 1)));
        }

        private static int MaximumSampleError(VideoFrame frame, ReadOnlySpan<byte> reference)
        {
            int offset = 0;
            int maximum = 0;
            for (int plane = 0; plane < frame.Planes.Count; plane++)
            {
                Assert.Equal(frame.Format.Height, frame.Planes[plane].Height);
                for (int row = 0; row < frame.Planes[plane].Height; row++)
                {
                    ReadOnlySpan<byte> values = frame.GetRow(plane, row);
                    foreach (byte value in values)
                    {
                        maximum = Math.Max(maximum, Math.Abs(value - reference[offset++]));
                    }
                }
            }
            Assert.Equal(reference.Length, offset);
            return maximum;
        }
    }
}
