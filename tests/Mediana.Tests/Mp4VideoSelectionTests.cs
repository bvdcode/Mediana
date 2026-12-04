// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Codecs.Png;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class Mp4VideoSelectionTests
    {
        [Fact]
        public async Task PreviewAndVideoOnlyEncodingIgnoreUnselectedMpegLayerTwo()
        {
            string directory = Path.Combine(AppContext.BaseDirectory, "Data", "Mp4");
            MediaBufferAllocator allocator = new(long.MaxValue);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory())
                .AddVideoDecoder(new H264DecoderFactory())
                .AddVideoEncoder(new H264EncoderFactory())
                .AddContainerWriter(new MpegTsWriterFactory())
                .Build();
            await using RandomAccessStreamByteSource multiplexed = new(File.OpenRead(Path.Combine(directory, "avc-mpeg-layer-ii.mp4")));
            await using RandomAccessStreamByteSource videoOnly = new(File.OpenRead(Path.Combine(directory, "avc-weighted.mp4")));
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(async () =>
            {
                await using ContainerSession container = await engine.OpenContainerAsync(multiplexed);
            });
            Assert.Contains("Layer III", error.Message);

            byte[] expectedPreview = await ExportAsync(videoOnly, 0);
            Assert.Equal(expectedPreview, await ExportAsync(multiplexed, 1));
            Assert.Equal(expectedPreview, await ExportAsync(multiplexed, null));
            Assert.Equal(await TranscodeAsync(videoOnly, 0), await TranscodeAsync(multiplexed, 1));
            Assert.Equal(0, allocator.AllocatedBytes);

            async Task<byte[]> ExportAsync(RandomAccessStreamByteSource source, int? streamIndex)
            {
                using MemoryStream preview = new();
                VisualExportResult result = await engine.ExportPreviewAsync(source, preview, new PngImageEncoder(), allocator, new()
                {
                    Input = new() { StreamIndex = streamIndex, Request = new() { Time = new(1, new(1, 1)) } },
                    ColorResolver = SdrPreviewColorPolicy.Resolve,
                    UnspecifiedSampleAspectRatio = SampleAspectRatio.Square
                });
                Assert.Equal((1L, 125, 62), (result.Frames, result.Width, result.Height));
                Assert.Equal(new MediaTimestamp(1, new(1, 1)), result.FirstTimestamp);
                return preview.ToArray();
            }

            async Task<byte[]> TranscodeAsync(RandomAccessStreamByteSource source, int streamIndex)
            {
                using MemoryStream output = new();
                await engine.TranscodeVideoAsync(source, output, "h264", "mpegts", allocator, new()
                {
                    StreamIndex = streamIndex,
                    OmitAudio = true,
                    ColorResolver = VideoColorPolicy.ResolveForEncoding
                });
                Assert.True(output.Length > 0);
                return output.ToArray();
            }
        }
    }
}
