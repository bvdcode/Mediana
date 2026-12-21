// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Containers.Adts;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class AacSbrStartupTests
    {
        private static string Root => Path.Combine(AppContext.BaseDirectory, "Data", "AacSbr");

        [Theory]
        [InlineData("transients-mono", 1)]
        [InlineData("transients-stereo", 2)]
        public async Task LateHeaderPreservesOutputClockAndOriginSeeks(string name, int channels)
        {
            byte[] file = await File.ReadAllBytesAsync(Path.Combine(Root, name + ".aac"));
            int offset = AdtsFrameHeader.Read(file).FrameBytes;
            List<string> warnings = [];
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AdtsReaderFactory())
                .AddAudioDecoder(new AacDecoderFactory(MediaValidationMode.Compatible, warnings.Add)).Build();
            await using ReadOnlyMemoryByteSource source = new(file.AsMemory(offset));
            await using AudioSession session = await engine.OpenAudioAsync(source);
            List<byte[]> sequential = [];
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(sequential.Count * 1024, new(1, 24000)), frame.Timestamp);
                    Assert.Equal(channels, frame.Format.Channels.Count);
                    Assert.Equal(48000, frame.Format.SampleRate);
                    Assert.Equal(2048, frame.SamplesPerChannel);
                    sequential.Add(frame.GetPlane(0).ToArray());
                }
            }
            Assert.Equal(15, sequential.Count);
            Assert.True(sequential[5].AsSpan().ContainsAnyExcept((byte)0));
            Assert.Contains("first SBR header", Assert.Single(warnings), StringComparison.Ordinal);
            foreach (int index in new[] { 0, 5, 11, 1 })
            {
                MediaTimestamp target = new(index * 1024, new(1, 24000));
                await session.SeekAsync(target);
                using AudioFrame? frame = await session.ReadFrameAsync();
                Assert.NotNull(frame);
                Assert.Equal(target, frame.Timestamp);
                Assert.True(frame.GetPlane(0).Span.SequenceEqual(sequential[index]));
            }
        }

        [Fact]
        public async Task DependentSbrPayloadCannotInitializeANonOriginRestart()
        {
            byte[][] packets = await AacSbrDecodeTestInput.ReadPacketsAsync(Root, 2);
            MediaBufferAllocator allocator = new(256 * 1024);
            using IMediaCodec<MediaPacket, AudioFrame> decoder = new AacDecoderFactory()
                .Create(AacSbrDecodeTestInput.Stream(2, true), allocator);
            IPacketPrerollDecoder preroll = Assert.IsAssignableFrom<IPacketPrerollDecoder>(decoder);
            preroll.ResetForPreroll(2, false);
            using MediaPacket dependent = AacSbrDecodeTestInput.Packet(allocator, packets[1], 1);
            Assert.Throws<InvalidDataException>(() => decoder.TrySend(dependent));
            Assert.Equal(dependent.Data.Length, allocator.AllocatedBytes);
        }
    }
}
