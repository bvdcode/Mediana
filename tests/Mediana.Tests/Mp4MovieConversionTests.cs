// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Containers.Mp4;
using Mediana.Core.Audio;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    [Collection("CommandLine")]
    public class Mp4MovieConversionTests
    {
        [Theory]
        [InlineData("Matroska", "avc-aac-attachment.mkv", 2)]
        [InlineData("Matroska", "movie-two-audio.mkv", 3)]
        [InlineData("Mp4", "avc-cabac-b-1.mp4", 1)]
        public async Task MovieEncodingSelectsVideoAndAvailableAudio(string folder, string file, int count)
        {
            DirectoryInfo temporary = Directory.CreateTempSubdirectory();
            try
            {
                string output = Path.Combine(temporary.FullName, "ready.mp4");
                string input = Path.Combine(AppContext.BaseDirectory, "Data", folder, file);
                (int code, _, string error) = await CliTests.RunAsync(["-i", input, output, "--video-codec", "H264", "--video-quality", "20"]);
                Assert.True(code == 0, error);
                byte[] data = await File.ReadAllBytesAsync(output);
                Assert.True(Mp4TestData.PayloadOffset(data, "moov") < Mp4TestData.PayloadOffset(data, "mdat"));
                await using TrackingRandomAccessSource source = new(data);
                await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, new MediaBufferAllocator(4 << 20));
                Assert.Equal(count, reader.Tracks.Count);
                Assert.Equal("h264", reader.Streams[0].CodecId);
                if (count == 3)
                {
                    Assert.Equal("eng", reader.Tracks[1].Language.Language);
                    Assert.Equal("rus", reader.Tracks[2].Language.Language);
                }
                foreach (Mp4TrackInfo audio in reader.Tracks.Skip(1))
                {
                    Assert.Equal("aac", audio.Stream.CodecId);
                    Assert.Equal(audio.DeclaredAudioSampleRate, audio.Stream.TimeBase.Denominator);
                    Assert.Equal(1024, audio.Edits[^1].MediaTime);
                    MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory())
                        .AddAudioDecoder(new AacDecoderFactory()).Build();
                    await using AudioSession decoded = await engine.OpenAudioAsync(source, new MediaBufferAllocator(4 << 20), new(), audio.Stream.StreamIndex);
                    using AudioFrame? first = await decoded.ReadFrameAsync();
                    Assert.NotNull(first);
                    Assert.True(first.SamplesPerChannel > 0);
                }
                Assert.All(reader.Tracks, track => Assert.True(track.SampleCount > 0));
            }
            finally { temporary.Delete(true); }
        }
    }
}
