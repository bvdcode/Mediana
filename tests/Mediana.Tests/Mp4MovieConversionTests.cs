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
        [InlineData("Matroska", "avc-aac-attachment.mkv", null)]
        [InlineData("Matroska", "avc-aac-attachment.mkv", 64000)]
        [InlineData("Mp4", "fragment-relative.mp4", null)]
        public async Task AutomaticMovieOutputUsesLibraryDecisions(string folder, string file, int? audioRate)
        {
            DirectoryInfo temporary = Directory.CreateTempSubdirectory();
            try
            {
                string input = Path.Combine(temporary.FullName, "video.bin");
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Data", folder, file), input);
                string output = Path.Combine(temporary.FullName, "movie.mp4");
                using FileStream source = File.OpenRead(input);
                using MemoryStream expected = new();
                MediaConversionResult result = await MediaFile.ConvertAsync(source, expected,
                    new(MediaOutputFormat.Mp4) { AudioBitRate = audioRate });
                List<string> args = ["-i", input, output];
                if (audioRate.HasValue)
                {
                    args.AddRange(["--audio-bit-rate", audioRate.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                }
                (int code, _, string error) = await CliTests.RunAsync(args.ToArray());
                Assert.True(code == 0, error);
                Assert.Equal(expected.ToArray(), await File.ReadAllBytesAsync(output));
                if (audioRate.HasValue)
                {
                    Assert.Equal(new MediaConversionResult(true, false), result);
                }
            }
            finally
            {
                temporary.Delete(true);
            }
        }

        [Theory]
        [InlineData("Matroska", "avc-aac-attachment.mkv")]
        [InlineData("Mp4", "fragment-relative.mp4")]
        public async Task ExplicitFastStartNeverReencodes(string folder, string file)
        {
            DirectoryInfo temporary = Directory.CreateTempSubdirectory();
            try
            {
                string input = Path.Combine(AppContext.BaseDirectory, "Data", folder, file);
                string output = Path.Combine(temporary.FullName, "movie.mp4");
                (int code, _, _) = await CliTests.RunAsync(["-i", input, "-map", "0", "-c", "copy", output]);
                Assert.Equal(Mediana.Cli.CliExitCodes.Unsupported, code);
                Assert.False(File.Exists(output));
            }
            finally
            {
                temporary.Delete(true);
            }
        }

        [Fact]
        public async Task ClassicMoviePreservesAllTracksUntilASelectionIsRequested()
        {
            DirectoryInfo temporary = Directory.CreateTempSubdirectory();
            try
            {
                string input = Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "movie-two-audio.mkv");
                string original = Path.Combine(temporary.FullName, "original.mp4");
                string complete = Path.Combine(temporary.FullName, "complete.mp4");
                string silent = Path.Combine(temporary.FullName, "silent.mp4");
                Assert.Equal(0, (await CliTests.RunAsync(["-i", input, original, "--video-codec", "H264"])).Code);
                Assert.Equal(0, (await CliTests.RunAsync(["-i", original, complete])).Code);
                Assert.Equal(await File.ReadAllBytesAsync(original), await File.ReadAllBytesAsync(complete));
                Assert.Equal(0, (await CliTests.RunAsync(["-i", original, silent, "--video-only"])).Code);
                using FileStream source = File.OpenRead(original);
                using MemoryStream expected = new();
                MediaConversionResult result = await MediaFile.ConvertAsync(source, expected,
                    new(MediaOutputFormat.Mp4) { IncludeAudio = false });
                Assert.Equal(new MediaConversionResult(true, null), result);
                Assert.Equal(expected.ToArray(), await File.ReadAllBytesAsync(silent));
            }
            finally
            {
                temporary.Delete(true);
            }
        }

        [Fact]
        public async Task WholeFileMapAndCopyProducesTheNativeFaststartOutput()
        {
            DirectoryInfo temporary = Directory.CreateTempSubdirectory();
            try
            {
                string input = Path.Combine(AppContext.BaseDirectory, "Data", "Mp4", "avc-aac.mp4");
                string first = Path.Combine(temporary.FullName, "native.mp4");
                string second = Path.Combine(temporary.FullName, "compatible.mp4");
                Assert.Equal(0, (await CliTests.RunAsync(["-i", input, first])).Code);
                (int code, _, string error) = await CliTests.RunAsync(["-i", input, "-map", "0", "-c", "copy", "-movflags", "+faststart", second]);
                Assert.True(code == 0, error);
                Assert.Equal(await File.ReadAllBytesAsync(first), await File.ReadAllBytesAsync(second));
            }
            finally { temporary.Delete(true); }
        }

        [Theory]
        [InlineData("-pix_fmt", "yuv444p")]
        [InlineData("-profile:a", "aac_he")]
        [InlineData("-movflags", "frag_keyframe")]
        public async Task UnsupportedOutputOptionsFailAtParsing(string option, string value)
        {
            (int code, _, string error) = await CliTests.RunAsync(["-i", "input.mkv", "-map", "0:V:0", "-c:v", "h264", option, value, "out.mp4"]);
            Assert.Equal(Mediana.Cli.CliExitCodes.Usage, code);
            Assert.Contains(option == "-movflags" ? "flag" : option, error);
        }

        [Theory]
        [InlineData("Mpeg1Video", "ipb.mpg", 2, true)]
        [InlineData("ReadSupport", "mixed.mpg", 2, true)]
        [InlineData("Matroska", "mpeg2-pcm.mkv", 2, true)]
        [InlineData("Matroska", "avc-unknown-display-unit.mkv", 1, true)]
        [InlineData("ReadSupport", "ffv1-small.avi", 1, true)]
        [InlineData("Mp4", "avc-444-8-cavlc-i.mp4", 1, true)]
        [InlineData("Matroska", "avc-aac-attachment.mkv", 2, false)]
        [InlineData("Matroska", "movie-two-audio.mkv", 3, false)]
        [InlineData("Matroska", "movie-two-audio.mkv", 3, true)]
        [InlineData("Mp4", "avc-cabac-b-1.mp4", 1, false)]
        [InlineData("Mp4", "avc-cabac-b-1.mp4", 1, true)]
        public async Task MovieEncodingSelectsVideoAndAvailableAudio(string folder, string file, int count, bool ffmpegOptions)
        {
            DirectoryInfo temporary = Directory.CreateTempSubdirectory();
            try
            {
                string output = Path.Combine(temporary.FullName, "ready.mp4");
                string input = Path.Combine(AppContext.BaseDirectory, "Data", folder, file);
                string[] arguments = ffmpegOptions
                    ? ["-i", input, "-map", "0:V:0", "-map", "0:a?", "-c:v", "libx264", "-pix_fmt", "yuv420p",
                        "-crf", "20", "-c:a", "aac", "-profile:a", "aac_low", "-b:a", "128k", "-movflags", "+faststart", output]
                    : ["-i", input, output, "--video-codec", "H264", "--video-quality", "20"];
                (int code, _, string error) = await CliTests.RunAsync(arguments);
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
