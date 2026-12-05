// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mpeg2;
using Mediana.Containers.Matroska;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MatroskaMpeg2Tests
    {
        [Fact]
        public async Task PictureBlocksDecodeInDisplayOrderAcrossGops()
        {
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddVideoDecoder(new Mpeg2DecoderFactory()).Build();
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "mpeg2-pcm.mkv");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using VideoSession session = await engine.OpenVideoAsync(source, 0);
            int[] luma = [69, 72, 72, 80, 80, 80, 76, 77, 77, 77, 77, 81];
            for (int i = 0; i < luma.Length; i++)
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
                Assert.Equal(new MediaTimestamp(i, new(1, 25)), frame.Timestamp);
                Assert.InRange((int)frame.GetRow(0, 7)[0], luma[i] - 2, luma[i] + 2);
            }
            Assert.Null(await session.ReadFrameAsync());
        }
    }
}
