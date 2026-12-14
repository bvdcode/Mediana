// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Png;
using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana.Tests
{
    public class MpegProgressiveTests
    {
        [Theory]
        [InlineData("timed-annexb.ts", 223200)]
        [InlineData("timed-mpeg2.mpg", 138600)]
        public async Task ProbeAndPreviewDoNotRequireTheTail(string file, long timestamp)
        {
            byte[] data = await WithPaddingAsync(file);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new MpegPsReaderFactory(MpegSystemsReadMode.Progressive))
                .AddContainer(new MpegTsReaderFactory(MpegSystemsReadMode.Progressive))
                .AddVideoDecoder(new Mpeg2DecoderFactory())
                .AddVideoDecoder(new H264AnnexBDecoderFactory())
                .Build();
            await using TrackingRandomAccessSource source = new(data, 731);
            MediaInfo info = await engine.ProbeAsync(source);
            Assert.Contains(info.Streams, stream => stream.Kind == MediaKind.Video);
            Assert.All(source.Reads, read => Assert.True(read.Offset + read.Length < data.Length / 2));
            source.Reads.Clear();
            using MemoryStream png = new();
            VisualOpenOptions input = new() { Request = new() { Time = new(1, new(1, 1)) } };
            VisualExportResult preview = await engine.ExportPreviewAsync(source, png, new PngImageEncoder(), allocator,
                new() { Input = input, ColorResolver = SdrPreviewColorPolicy.Resolve, UnspecifiedSampleAspectRatio = SampleAspectRatio.Square });
            Assert.Equal(new MediaTimestamp(timestamp, new(1, 90000)), preview.FirstTimestamp);
            Assert.Equal((64, 48), (preview.Width, preview.Height));
            Assert.All(source.Reads, read => Assert.True(read.Offset + read.Length < data.Length / 2));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("mixed.ts")]
        [InlineData("mixed.mpg")]
        public async Task SequentialPesPreservePayloadsAndReportLateCorruption(string file)
        {
            byte[] data = await WithPaddingAsync(file);
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            IContainerReaderFactory Create(MpegSystemsReadMode mode) => Path.GetExtension(file) switch
            {
                ".ts" => new MpegTsReaderFactory(mode),
                ".mpg" => new MpegPsReaderFactory(mode),
                _ => throw new ArgumentException(nameof(file))
            };
            await using TrackingRandomAccessSource source = new(data);
            byte[][] expected;
            await using (IContainerReader reader = await Create(MpegSystemsReadMode.Complete).OpenAsync(source, allocator))
            {
                expected = await CollectAsync(reader);
            }
            IContainerReaderFactory progressive = Create(MpegSystemsReadMode.Progressive);
            await using (IContainerReader reader = await progressive.OpenAsync(source, allocator))
            {
                Assert.All(reader.Info.StreamInfo!.Values, stream => Assert.Null(stream.PacketIndex));
                Assert.Equal(expected, await CollectAsync(reader));
                Assert.Null(await reader.ReadPacketAsync());
            }
            data[^188] = 0xFF;
            if (file.EndsWith(".mpg", StringComparison.Ordinal)) { data[^2048] = 0xFF; }
            await using (IContainerReader reader = await progressive.OpenAsync(source, allocator))
            {
                using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                await Assert.ThrowsAsync<InvalidDataException>(() => CollectAsync(reader));
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(source.IsDisposed);
        }

        private static async Task<byte[][]> CollectAsync(IContainerReader reader)
        {
            List<byte>[] bytes = reader.Streams.Select(_ => new List<byte>()).ToArray();
            while (await reader.ReadPacketAsync() is MediaPacket packet)
            {
                using (packet)
                {
                    bytes[packet.StreamIndex].AddRange(packet.Data.Span);
                }
            }
            return bytes.Select(list => list.ToArray()).ToArray();
        }

        private static async Task<byte[]> WithPaddingAsync(string file)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", file));
            byte[] packet = Path.GetExtension(file) switch
            {
                ".ts" => [0x47, 0x1f, 0xff, 0x10, .. new byte[184]],
                ".mpg" => [0, 0, 1, 0xbe, 7, 0xfa, .. new byte[2042]],
                _ => throw new ArgumentException(nameof(file))
            };
            using MemoryStream data = new();
            data.Write(input);
            while (data.Length < 1024 * 1024) { data.Write(packet); }
            return data.ToArray();
        }
    }
}
