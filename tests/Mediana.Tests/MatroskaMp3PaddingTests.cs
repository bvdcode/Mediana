// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Mp3;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaMp3PaddingTests
    {
        [Fact]
        public async Task ExcessivePaddingIsRejectedWithoutRetainingIndexStorage()
        {
            byte[] file = await ReadWithPaddingAsync(24_100_000);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(file);
            await Assert.ThrowsAsync<InvalidDataException>(() => MatroskaReader.OpenAsync(source, allocator).AsTask());
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(1007)]
        [InlineData(-1007)]
        public async Task PacketReadsAndDecodedPcmHonorBothPaddingEdges(int padding)
        {
            byte[] file = await ReadWithPaddingAsync(Math.Sign(padding) * 20_979_167);
            TimeBase clock = new(1, 48000);
            MediaBufferAllocator allocator = new(1 << 20);
            await using TrackingRandomAccessSource source = new(file);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                Assert.Equal(6, reader.GetPacketCount(0));
                using MediaPacket indexed = await reader.ReadPacketAtAsync(0, 5);
                Assert.True(indexed.TryGetSideData(AudioPacketPadding.Kind, out MediaPacketSideDataView data));
                Assert.Equal(padding, AudioPacketPadding.Read(data).Samples);
                Assert.Equal(new MediaDuration(1152, clock), indexed.Duration);
                Assert.Equal(new MediaDuration(145, clock), reader.GetPresentationDuration(0, 5));
                Assert.Equal(indexed.Duration, reader.GetPacketTiming(0, 5).Duration);
                for (int frame = 0; frame < 6; frame++)
                {
                    using MediaPacket sequential = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
                    if (frame == 5)
                    {
                        Assert.Equal(indexed.Data.ToArray(), sequential.Data.ToArray());
                        Assert.Equal(indexed.Duration, sequential.Duration);
                        Assert.Equal(indexed.PresentationTime, sequential.PresentationTime);
                        Assert.Equal(indexed.GetSideData(0).Data.ToArray(), sequential.GetSideData(0).Data.ToArray());
                    }
                }
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddAudioDecoder(new Mp3DecoderFactory()).Build();
            await using AudioSession audio = await engine.OpenAudioAsync(source, 0);
            int samples = 0;
            MediaTimestamp? last = null;
            while (await audio.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    samples += frame.SamplesPerChannel;
                    last = frame.Timestamp;
                }
            }
            Assert.Equal(5905, samples);
            Assert.Equal(new MediaTimestamp(4655 + Math.Max(0, -padding), clock), last?.Rescale(clock, TimestampRounding.NearestEven));
        }

        [Theory]
        [InlineData(30_000_000, 1152, 864, 0)]
        [InlineData(-30_000_000, 0, 864, 1152)]
        public async Task LacedPaddingCanDiscardAnEntireFrameAndPartOfItsNeighbor(
            long nanoseconds, int first, int second, int third)
        {
            MediaBufferAllocator allocator = new(1 << 20);
            byte[] input = await ReadWithPaddingAsync(20_979_167);
            List<byte> payload = [2];
            await using (TrackingRandomAccessSource original = new(input))
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(original, allocator))
            {
                for (int i = 0; i < 3; i++)
                {
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                    payload.AddRange(packet.Data.Span);
                }
            }
            byte[] audio = Field(0xE1, [.. Float(0xB5, 48000), .. Unsigned(0x9F, 1)]);
            byte[] track = Field(0x1654AE6B, Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 2),
                .. Unsigned(0x83, 2), .. Field(0x86, "A_MPEG/L3"u8), .. audio]));
            byte[] group = Field(0xA0, [.. Block(0xA1, flags: 4, payload: payload.ToArray()), .. Signed(0x75A2, nanoseconds)]);
            byte[] file = Document(Field(0x1549A966, InfoFields), track, Cluster(Unsigned(0xE7, 0), group));
            await using TrackingRandomAccessSource source = new(file, maxRead: 3);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                int[] lengths = [first, second, third];
                for (int i = 0; i < lengths.Length; i++)
                {
                    Assert.Equal(new MediaDuration(lengths[i], new(1, 48000)), reader.GetPresentationDuration(0, i));
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                    int padding = packet.TryGetSideData(AudioPacketPadding.Kind, out MediaPacketSideDataView sideData)
                        ? AudioPacketPadding.Read(sideData).Samples : 0;
                    Assert.Equal(Math.Sign(nanoseconds) * (1152 - lengths[i]), padding);
                }
            }
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddAudioDecoder(new Mp3DecoderFactory()).Build();
            await using AudioSession session = await engine.OpenAudioAsync(source, 0);
            List<int> decoded = [];
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    decoded.Add(frame.SamplesPerChannel);
                }
            }
            Assert.Equal(new[] { first, second, third }.Where(count => count > 0), decoded);
        }

        private static async Task<byte[]> ReadWithPaddingAsync(int nanoseconds)
        {
            byte[] file = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "mp3-padding.mka"));
            int element = file.AsSpan().IndexOf(new byte[] { 0x75, 0xa2, 0x84, 0x01, 0x40, 0x1d, 0xdf });
            Assert.True(element >= 0);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(element + 3), nanoseconds);
            return file;
        }
    }
}
