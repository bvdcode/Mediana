// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Pcm;
using Mediana.Containers.Avi;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Audio;
using Mediana.Processing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class AviOnDemandHlsTests
    {
        [Fact]
        public async Task AvcCopyCutsAtAnIdrWhenTargetDurationIsShorterThanTheGop()
        {
            using FileStream input = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", "Avi", "h264-avcc.avi"));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
            {
                IncludeAudio = false,
                SegmentDuration = TimeSpan.FromMilliseconds(500)
            });

            Assert.True(session.Plan.CopiesVideo);
            TimeBase clock = new(1, 90000);
            foreach (int number in new[] { 3, 0, 2, 1 })
            {
                using MemoryStream output = new();
                HlsMediaSegment segment = await session.WriteSegmentAsync(number, output);
                Assert.Equal(new MediaTimestamp(number * 90000, clock), segment.Start);
                Assert.Equal(new MediaDuration(90000, clock), segment.Duration);
                Assert.True(output.Length > 0);
            }
            Assert.Equal(4, session.SegmentCount);
        }

        [Fact]
        public async Task OpenDmlHlsIncludesPicturesBeyondTheLegacyStreamLength()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Avi", "mjpeg-pcm.avi"));
            int streamHeader = bytes.AsSpan().IndexOf("strh"u8);
            int extendedHeader = bytes.AsSpan().IndexOf("dmlh"u8);
            Assert.True(bytes.AsSpan(extendedHeader - 12, 4).SequenceEqual("JUNK"u8));
            "LIST"u8.CopyTo(bytes.AsSpan(extendedHeader - 12));
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(extendedHeader + 8), 12);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(streamHeader + 40), 6);

            using MemoryStream input = new(bytes, writable: false);
            MediaInfo info = await MediaFile.ProbeAsync(input);
            Assert.Equal(new MediaDuration(12, new(1, 8)), info.Duration);
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
            {
                IncludeAudio = false,
                SegmentDuration = TimeSpan.FromMilliseconds(500)
            });
            Assert.Equal(3, session.SegmentCount);
            using MemoryStream output = new();
            HlsMediaSegment last = await session.WriteSegmentAsync(2, output);
            Assert.Equal(new MediaTimestamp(90000, new(1, 90000)), last.Start);
            Assert.Equal(new MediaDuration(45000, new(1, 90000)), last.Duration);
            Assert.True(output.Length > 0);
        }

        [Fact]
        public async Task ShortStreamHeaderSupportsAutomaticProbePreviewAndHls()
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Avi", "mjpeg-pcm.avi"));
            int header = bytes.AsSpan().IndexOf("strh"u8);
            Assert.Equal(56u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(header + 4)));
            // A zero-length JUNK chunk occupies the omitted rectangle's space, preserving every index offset.
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(header + 4), 48);
            "JUNK\0\0\0\0"u8.CopyTo(bytes.AsSpan(header + 8 + 48));
            using MemoryStream source = new(bytes, writable: false);
            List<string> warnings = [];
            MediaInfo info = await MediaFile.ProbeAsync(source, warningHandler: warnings.Add);
            Assert.Contains(warnings, message => message.Contains("rcFrame", StringComparison.Ordinal));
            Assert.NotNull(info.PrimaryVideoStream);
            VideoStreamMetadata metadata = Assert.IsType<VideoStreamMetadata>(info.StreamMetadata[info.PrimaryVideoStream.StreamIndex]);
            VideoStreamConfiguration configuration = Assert.Single(metadata.Configurations);
            Assert.Equal((64, 48), (configuration.Width, configuration.Height));

            using MemoryStream png = new();
            VisualExportResult frame = await MediaFile.ExtractFrameAsync(source, png, TimeSpan.FromSeconds(1));
            Assert.Equal((64, 48), (frame.Width, frame.Height));
            Assert.True(png.Length > 0);

            await using MediaHlsSession hls = await MediaFile.OpenHlsAsync(source, new() { SegmentDuration = TimeSpan.FromMilliseconds(500) });
            Assert.Equal(3, hls.SegmentCount);
            using MemoryStream segment = new();
            await hls.WriteSegmentAsync(1, segment);
            Assert.True(segment.Length > 0);
            Assert.Equal(0, source.Position);
        }

        [Fact]
        public async Task AudiovisualColdSegmentsAreIndependentOfRequestOrderAndReadOnlyLocalPayload()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Avi", "mjpeg-pcm.avi"));
            MediaBufferAllocator allocator = new(8 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(input);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory()).AddVideoDecoder(new MjpegDecoderFactory()).Build();
            VideoFormat format;
            await using (VideoSession probe = await engine.OpenVideoAsync(source))
            {
                using VideoFrame frame = await probe.ReadFrameAsync() ?? throw new InvalidDataException("Missing AVI picture.");
                format = frame.Format;
            }
            await using (AviReader reader = await AviReader.OpenAsync(source, allocator))
            {
                AudioFormat audio = PcmConfiguration.ReadWaveFormat(reader.Streams[1].Configuration.Span, out _)!.Format;
                source.Reads.Clear();
                long retained = allocator.AllocatedBytes;
                await using AvcHlsTranscodeSession session = AvcHlsTranscodeSession.Create(reader, 0, new MjpegDecoderFactory(), format,
                    new MediaDuration(500, new(1, 1000)), allocator,
                    preparation: new VideoPreparationOptions { RgbConversion = new() },
                    audioEncoding: new HlsAacEncoding(1, new PcmDecoderFactory(), audio, new(new(0, new(1, 48000)), new(72000, new(1, 48000)))));
                session.ReuseVideoDecoder = false;
                Assert.Empty(source.Reads);
                Assert.Equal(2, session.Streams.Count);
                Assert.Equal(3, session.Windows.Count);
                using MemoryStream initialization = new();
                await session.WriteInitializationAsync(initialization);
                Assert.Empty(source.Reads);
                byte[]? repeated = null;
                foreach (int index in new[] { 2, 0, 1, 2 })
                {
                    source.Reads.Clear();
                    using MemoryStream fragment = new();
                    HlsMediaSegment result = await session.WriteSegmentAsync(index, fragment);
                    Assert.Equal(new MediaTimestamp(index * 500, new(1, 1000)), result.Start);
                    Assert.True(fragment.Length > 0);
                    Assert.True(source.Reads.Sum(read => read.Length) < input.Length * 3 / 4);
                    Assert.Equal(retained, allocator.AllocatedBytes);
                    if (index == 2)
                    {
                        if (repeated is not null) { Assert.Equal(repeated, fragment.ToArray()); }
                        repeated = fragment.ToArray();
                    }
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
