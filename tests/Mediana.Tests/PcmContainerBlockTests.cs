// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Mediana.Codecs.Pcm;
using Mediana.Containers.Aiff;
using Mediana.Containers.Avi;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class PcmContainerBlockTests
    {
        [Theory]
        [InlineData("adpcm_ms.avi", 8000, "a5200e7102a07399517ea163610a4cc2448994f687226f154ad76f52d3ccc4b9")]
        [InlineData("adpcm_ima_wav.avi", 8000, "d1ea631b83d7607da8a604ac160f3d3c2b4d8e4cd6f025829b22cbaa27cd93ee")]
        [InlineData("pcm_mulaw.avi", 8000, "7c796cd36eb2962c0a11af71be57e957c3a0c02f241691cac6d96e259ced9648")]
        [InlineData("pcm_alaw.mov", 8000, "ca3162236a50b0b0c52f39115c4c7f5ebeaf3a8ef80fdbde6ed6091f03f58499")]
        [InlineData("pcm_f32be.mp4", 8000, "ba4fc2eee8b3759e427908b5bf13d0c44d9eb3f8ac81c1b539f98d2dc9c077ab")]
        [InlineData("pcm_s24be.mov", 8000, "c1315cf39875cb6006217866601801c43a96fa090531b346535e412d8fa19069")]
        [InlineData("pcm_f64le.mov", 96000, "3e9d3fb429ae412dda91ce220d7b2555d38e8ceada18ecdf79e0dd55445068b0")]
        public async Task IndexedBlocksMatchFfmpegAndSeekAfterEof(string file, int rate, string expected)
        {
            byte[] bytes = await ReadAsync(file);
            await CheckIndexedAudioAsync(CreateEngine(new() { ValidationMode = MediaValidationMode.Strict }), bytes, rate, expected);
        }

        [Fact]
        public async Task Packed24RequiresEitherMatchingPrecisionOrUnambiguousRecovery()
        {
            const string expected = "c1315cf39875cb6006217866601801c43a96fa090531b346535e412d8fa19069";
            byte[] bytes = await ReadAsync("pcm_s24le.mp4");
            int precision = bytes.AsSpan().IndexOf("pcmC"u8) + 9;
            Assert.Equal(32, bytes[precision]);
            MediaEngine strict = CreateEngine(new() { ValidationMode = MediaValidationMode.Strict });
            await AssertInvalidAsync(strict, bytes);

            List<string> warnings = [];
            MediaEngine compatible = CreateEngine(new() { WarningHandler = warnings.Add });
            await CheckIndexedAudioAsync(compatible, bytes, 8000, expected);
            Assert.NotEmpty(warnings);
            Assert.All(warnings, message => Assert.Contains("24-bit", message));

            byte[] ambiguous = bytes.ToArray();
            int sampleDelta = ambiguous.AsSpan().IndexOf("stts"u8) + 16;
            BinaryPrimitives.WriteUInt32BigEndian(ambiguous.AsSpan(sampleDelta), 2);
            await AssertInvalidAsync(compatible, ambiguous);
            bytes[precision] = 24;
            await CheckIndexedAudioAsync(strict, bytes, 8000, expected);
        }

        [Theory]
        [InlineData("alaw", WaveCompressedAudioEncoding.ALaw)]
        [InlineData("ALAW", WaveCompressedAudioEncoding.ALaw)]
        [InlineData("ulaw", WaveCompressedAudioEncoding.MuLaw)]
        [InlineData("ULAW", WaveCompressedAudioEncoding.MuLaw)]
        public async Task AiffCompandedAudioPreservesInterleaving(string tag, WaveCompressedAudioEncoding encoding)
        {
            byte[] codes = [0, 127, 128, 255];
            byte[] bytes = AiffTestInput.File(true, ("FVER", [0xa2, 0x80, 0x51, 0x40]),
                ("COMM", AiffTestInput.Common(compression: tag)), ("SSND", AiffTestInput.Sound(codes)));
            MediaEngine engine = CreateEngine(new());
            await using RandomAccessStreamByteSource input = new(new MemoryStream(bytes));
            await using AudioSession session = await engine.OpenAudioAsync(input);
            using AudioFrame? frame = await session.ReadFrameAsync();
            Assert.NotNull(frame);
            Assert.Equal(2, frame.SamplesPerChannel);
            Assert.Equal(48000, frame.Format.SampleRate);
            G711 law = encoding switch
            {
                WaveCompressedAudioEncoding.ALaw => G711.ALaw,
                WaveCompressedAudioEncoding.MuLaw => G711.MuLaw,
                _ => throw new ArgumentOutOfRangeException(nameof(encoding))
            };
            Assert.Equal(codes.Select(law.Decode), MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span).ToArray());
            Assert.Null(await session.ReadFrameAsync());
        }

        private static async Task CheckIndexedAudioAsync(MediaEngine engine, byte[] bytes, int rate, string expected)
        {
            await using RandomAccessStreamByteSource input = new(new MemoryStream(bytes));
            MediaInfo info = await engine.ProbeAsync(input);
            AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[0]);
            Assert.Equal(rate, metadata.SampleRate);
            Assert.Equal(2, metadata.ChannelCount);
            await using AudioSession audio = await engine.OpenAudioAsync(input);
            Assert.True(audio.CanSeek);
            TimeBase clock = new(1, rate);
            using MemoryStream pcm = new();
            int samples = 0;
            while (await audio.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(samples, clock), frame.Timestamp);
                    samples += frame.SamplesPerChannel;
                    pcm.Write(frame.GetPlane(0).Span);
                }
            }
            byte[] output = pcm.ToArray();
            Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(output)));
            int stride = output.Length / samples;
            foreach (int target in new[] { samples - 1, 0, samples / 2 })
            {
                await audio.SeekAsync(new MediaTimestamp(target, clock));
                using AudioFrame? seek = await audio.ReadFrameAsync();
                Assert.NotNull(seek);
                Assert.NotNull(seek.Timestamp);
                int start = checked((int)seek.Timestamp.Value.Rescale(clock, TimestampRounding.TowardZero).Value);
                Assert.InRange(target, start, start + seek.SamplesPerChannel - 1);
                Assert.Equal(output.AsSpan(start * stride, seek.SamplesPerChannel * stride), seek.GetPlane(0).Span);
            }
        }

        private static async Task AssertInvalidAsync(MediaEngine engine, byte[] data)
        {
            await using RandomAccessStreamByteSource input = new(new MemoryStream(data));
            await Assert.ThrowsAsync<InvalidDataException>(async () => await engine.ProbeAsync(input));
        }

        private static Task<byte[]> ReadAsync(string file) =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", "block-" + file));

        private static MediaEngine CreateEngine(Mp4ReadOptions options)
        {
            MediaEngineBuilder builder = new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(options))
                .AddContainer(new AviReaderFactory())
                .AddContainer(new AiffReaderFactory())
                .AddAudioDecoder(new PcmDecoderFactory())
                .AddStreamMetadataReader(new PcmStreamMetadataReader());
            foreach (WaveCompressedAudioEncoding encoding in new[] { WaveCompressedAudioEncoding.ALaw, WaveCompressedAudioEncoding.MuLaw,
                WaveCompressedAudioEncoding.MicrosoftAdpcm, WaveCompressedAudioEncoding.ImaAdpcm })
            {
                WaveCompressedAudioCodec codec = new(encoding);
                builder.AddAudioDecoder(codec).AddStreamMetadataReader(codec);
            }
            return builder.Build();
        }
    }
}
