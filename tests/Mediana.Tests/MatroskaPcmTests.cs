// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using Mediana.Codecs.Pcm;
using Mediana.Containers.Matroska;
using Mediana.Core.Audio;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.IO;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaPcmTests
    {
        [Theory]
        [InlineData("A_PCM/INT/LIT", 8, "00FF", "00FF")]
        [InlineData("A_PCM/INT/BIG", 8, "00FF", "00FF")]
        [InlineData("A_PCM/INT/LIT", 16, "0080FF7F", "0080FF7F")]
        [InlineData("A_PCM/INT/BIG", 16, "80007FFF", "0080FF7F")]
        [InlineData("A_PCM/INT/LIT", 24, "112283FFEEDD", "0011228300FFEEDD")]
        [InlineData("A_PCM/INT/BIG", 24, "832211DDEEFF", "0011228300FFEEDD")]
        [InlineData("A_PCM/INT/LIT", 32, "11223384AABBCCDD", "11223384AABBCCDD")]
        [InlineData("A_PCM/INT/BIG", 32, "84332211DDCCBBAA", "11223384AABBCCDD")]
        [InlineData("A_PCM/FLOAT/IEEE", 32, "000080BF0000003F", "000080BF0000003F")]
        [InlineData("A_PCM/FLOAT/IEEE", 64, "000000000000F0BF000000000000E03F", "000000000000F0BF000000000000E03F")]
        public async Task LacedSampleBlocksRetainPrecisionAndTiming(string codec, int depth, string encoded, string decoded)
        {
            byte[] packet = Convert.FromHexString(encoded);
            byte[] file = Build(codec, depth, Block(flags: 0x84, payload: [1, .. packet, .. packet]));
            await using RandomAccessStreamByteSource source = new(new MemoryStream(file));
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new MatroskaReaderFactory())
                .AddAudioDecoder(new PcmDecoderFactory()).Build();
            MediaInfo info = await engine.ProbeAsync(source);
            Assert.Equal("pcm", Assert.Single(info.Streams).CodecId);
            AudioStreamMetadata audio = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[0]);
            Assert.Equal(44100, audio.SampleRate);
            Assert.Equal(2, audio.ChannelCount);
            Assert.Equal(depth, audio.BitsPerSample);
            await using AudioSession session = await engine.OpenAudioAsync(source, 0);
            byte[] expected = Convert.FromHexString(decoded);
            for (int i = 0; i < 2; i++)
            {
                using AudioFrame frame = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                Assert.Equal(new MediaTimestamp(i, new(1, 44100)), frame.Timestamp);
                Assert.Equal(1, frame.SamplesPerChannel);
                byte[] actual = frame.GetPlane(0).ToArray();
                if (!BitConverter.IsLittleEndian)
                {
                    for (int offset = 0; offset < actual.Length; offset += frame.Format.BytesPerSample)
                    { Array.Reverse(actual, offset, frame.Format.BytesPerSample); }
                }
                Assert.Equal(expected, actual);
            }
            Assert.Null(await session.ReadFrameAsync());
        }

        [Fact]
        public async Task RejectsIncompleteInterleavedPcmPacket()
        {
            byte[] file = Build("A_PCM/INT/LIT", 24, Block(payload: [1, 2, 3]));
            await RejectOpenAsync<InvalidDataException>(file);
        }

        private static byte[] Build(string codec, int depth, byte[] block)
        {
            byte[] track = Field(0xAE, [.. Unsigned(0xD7, 1), .. Unsigned(0x73C5, 1), .. Unsigned(0x83, 2),
                .. Field(0x86, Encoding.ASCII.GetBytes(codec)), .. Field(0xE1,
                    [.. Float(0xB5, 44100), .. Unsigned(0x9F, 2), .. Unsigned(0x6264, (ulong)depth)])]);
            return Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track), Cluster(Unsigned(0xE7, 0), block));
        }
    }
}
