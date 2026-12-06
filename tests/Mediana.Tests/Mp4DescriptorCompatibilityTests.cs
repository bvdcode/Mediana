// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Mp4DescriptorCompatibilityTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        [InlineData(6)]
        public async Task DecoderWrapperMayOverlapTheFollowingSlDescriptor(int overlap)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp4", "avc-aac.mp4"));
            int esds = bytes.AsSpan().IndexOf("esds"u8);
            byte[] header = [4, 0x80, 0x80, 0x80, 23];
            int decoder = bytes.AsSpan(esds, 46).IndexOf(header);
            Assert.True(decoder >= 0);
            bytes[esds + decoder + header.Length - 1] += (byte)overlap;
            List<string> warnings = [];
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { WarningHandler = warnings.Add }))
                .AddAudioDecoder(new AacDecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(new MemoryStream(bytes));
            await using AudioSession audio = await engine.OpenAudioAsync(source, 1);
            Assert.Equal(Convert.FromHexString("118856E500"), audio.Stream.Configuration.ToArray());
            using AudioFrame frame = Assert.IsType<AudioFrame>(await audio.ReadFrameAsync());
            Assert.Equal(48000, frame.Format.SampleRate);
            Assert.Contains("esds", Assert.Single(warnings), StringComparison.Ordinal);

            MediaEngine strict = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Strict
            })).Build();
            await Assert.ThrowsAsync<InvalidDataException>(async () => await strict.OpenContainerAsync(source));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(4, true)]
        public async Task DescriptorDamageStaysWithinItsTrack(int tag, bool unsupportedCodec = false)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Mp4", "avc-aac.mp4");
            byte[] bytes = await File.ReadAllBytesAsync(path);
            int start = bytes.AsSpan().IndexOf("esds"u8) + 8;
            byte[] prefix = [(byte)tag, 0x80, 0x80, 0x80];
            int offset = bytes.AsSpan(start, 42).IndexOf(prefix);
            Assert.True(offset >= 0);
            if (unsupportedCodec)
            {
                bytes[start + offset + prefix.Length + 1] = 0xff;
            }
            else
            {
                bytes[start + offset + prefix.Length] = 0x7f;
            }

            List<string> warnings = [];
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { WarningHandler = warnings.Add }))
                .AddAudioDecoder(new AacDecoderFactory()).AddVideoDecoder(new H264DecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(new MemoryStream(bytes));
            await using ContainerSession container = await engine.OpenContainerAsync(source);
            Assert.Equal("h264", container.Streams[0].CodecId);
            Assert.Contains("esds", Assert.Single(warnings), StringComparison.Ordinal);
            await using (VideoSession video = engine.OpenVideo(container))
            {
                using VideoFrame frame = Assert.IsType<VideoFrame>(await video.ReadFrameAsync());
                Assert.True(frame.Format.Width > 0);
            }
            Type failure = unsupportedCodec ? typeof(NotSupportedException) : typeof(InvalidDataException);
            if (unsupportedCodec || tag == 5)
            {
                Assert.Equal("mp4.mp4a", container.Streams[1].CodecId);
                await Assert.ThrowsAsync(failure, async () => await engine.OpenAudioAsync(source, 1));
            }
            else
            {
                Assert.Equal("aac", container.Streams[1].CodecId);
                Assert.Equal(Convert.FromHexString("118856E500"), container.Streams[1].Configuration.ToArray());
                await using AudioSession audio = await engine.OpenAudioAsync(source, 1);
                using AudioFrame frame = Assert.IsType<AudioFrame>(await audio.ReadFrameAsync());
                Assert.Equal(48000, frame.Format.SampleRate);
            }
            MediaEngine strict = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Strict
            })).Build();
            await Assert.ThrowsAsync(failure, async () => await strict.OpenContainerAsync(source));
        }
    }
}
