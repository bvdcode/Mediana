// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Mp3;
using Mediana.Containers.Avi;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Mp3IndexedSeekTests
    {
        [Theory]
        [InlineData("Avi", "mjpeg-mp3.avi")]
        [InlineData("Matroska", "mp3-low-rate.mka")]
        [InlineData("Mp4", "avc-mp3-44.mp4")]
        [InlineData("Mp4", "avc-mp3-22.mp4")]
        public async Task ForwardAndBackwardSeeksMatchContinuousPcmWithBoundedPacketReads(string directory, string file)
        {
            Mp3DecoderFactory decoderFactory = new();
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddContainer(new MatroskaReaderFactory()).AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddAudioDecoder(decoderFactory).Build();
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            string path = Path.Combine(AppContext.BaseDirectory, "Data", directory, file);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            List<(MediaTimestamp Time, byte[] Samples)> expected = [];
            int required;
            await using (AudioSession sequential = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                using IMediaCodec<MediaPacket, AudioFrame> decoder = decoderFactory.Create(sequential.Stream, allocator);
                required = Assert.IsAssignableFrom<IPacketPrerollDecoder>(decoder).RequiredPrerollPackets;
                while (await sequential.ReadFrameAsync() is AudioFrame frame)
                {
                    using (frame)
                    {
                        expected.Add((frame.Timestamp!.Value, frame.GetPlane(0).ToArray()));
                    }
                }
            }
            Assert.True(expected.Count > required + 3);
            int[] targets = [expected.Count - 2, 1, expected.Count / 2, 0];
            await using (AudioSession seeking = await engine.OpenAudioAsync(source, allocator,
                new() { MaxPacketReads = 2L * (required + 1) + 3 }, streamIndex: null))
            {
                Assert.True(seeking.CanSeek);
                foreach (int index in targets)
                {
                    (MediaTimestamp time, byte[] samples) = expected[index];
                    await seeking.SeekAsync(time);
                    using AudioFrame output = Assert.IsType<AudioFrame>(await seeking.ReadFrameAsync());
                    Assert.Equal(time, output.Timestamp);
                    Assert.Equal(samples, output.GetPlane(0).ToArray());
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
