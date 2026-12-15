// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Mp2;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaMp2Tests
    {
        [Fact]
        public async Task LacedLayer2FramesHaveNativeConfigurationAndSeekableSampleTiming()
        {
            byte[] audio = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mp2", "joint.mp2"));
            Mp2FrameHeader header = Mp2FrameHeader.Read(audio);
            int bytes = header.FrameBytes;
            Assert.Equal(bytes, Mp2FrameHeader.Read(audio.AsSpan(bytes)).FrameBytes);
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 17), .. Unsigned(0x83, 2),
                .. Field(0x86, "A_MPEG/L2"u8), .. Field(0xE1, [.. Float(0xB5, header.SampleRate), .. Unsigned(0x9F, (ulong)header.ChannelCount)])]);
            byte[] file = Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track),
                Cluster(Unsigned(0xE7, 0), Block(flags: 0x84, payload: [1, .. audio.AsSpan(0, 2 * bytes)])));
            MediaBufferAllocator allocator = new(256 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddAudioDecoder(new Mp2DecoderFactory()).Build();
            await using EbmlElementTestSource source = new(file);
            MediaTimestamp second = new(Mp2FrameHeader.SamplesPerFrame, new(1, header.SampleRate));
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                EncodedStreamInfo stream = Assert.Single(reader.Streams);
                Assert.Equal(Mp2FrameHeader.CodecId, stream.CodecId);
                Assert.Equal(StreamFormats.Mp2, stream.Format);
                Assert.Equal(audio[..Mp2FrameHeader.HeaderBytes], stream.Configuration.ToArray());
                Assert.Equal(2, reader.GetPacketCount(0));
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, 1);
                Assert.Equal(second, packet.PresentationTime);
                Assert.Equal(audio[bytes..(2 * bytes)], packet.Data.ToArray());
            }
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                using AudioFrame first = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                using AudioFrame expected = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                Assert.Equal(Mp2FrameHeader.SamplesPerFrame, first.SamplesPerChannel);
                await session.SeekAsync(second);
                using AudioFrame actual = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                Assert.Equal(second, actual.Timestamp);
                Assert.Equal(expected.GetPlane(0).ToArray(), actual.GetPlane(0).ToArray());
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
