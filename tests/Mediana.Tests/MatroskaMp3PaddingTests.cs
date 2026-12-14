// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Mp3;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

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
