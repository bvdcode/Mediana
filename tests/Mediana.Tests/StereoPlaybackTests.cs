// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs.Aac;
using Mediana.Codecs.Pcm;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core.Audio;
using Mediana.Core.Timing;
using Mediana.IO;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class StereoPlaybackTests
    {
        private static readonly MediaEngine engine = new MediaEngineBuilder()
            .AddContainer(new MatroskaReaderFactory())
            .AddContainer(new Mp4ReaderFactory())
            .AddAudioDecoder(new PcmDecoderFactory())
            .AddAudioDecoder(new AacDecoderFactory())
            .Build();

        [Fact]
        public async Task InterleavesSequentialMonoTracksWhenRightPacketsArriveFirst()
        {
            byte[] file = TwoTracks(Samples(2, 0, 8, 64), Samples(2, 8, 8, 64), Samples(1, 0, 16, 192));
            await using ShortReadSource input = new(file, 29);
            await using PlaybackSession player = await engine.OpenPlaybackAsync(input, new() { RightAudioStreamIndex = 1 });
            int samples = 0;
            await player.AdvanceAsync(TimeSpan.FromSeconds(1), (frame, _) =>
            {
                AudioFrame audio = frame.Audio!;
                ReadOnlySpan<float> pcm = MemoryMarshal.Cast<byte, float>(audio.GetPlane(0).Span);
                for (int i = 0; i < audio.SamplesPerChannel; i++, samples++)
                {
                    Assert.Equal(0.5f, pcm[2 * i]);
                    Assert.Equal(-0.5f, pcm[2 * i + 1]);
                }
                return ValueTask.CompletedTask;
            });
            Assert.Equal(16, samples);
            Assert.True(player.HasEnded);
            Assert.False(player.CanSeek);
        }

        [Fact]
        public async Task PairsOnlyOverlappingSamplesAndKeepsTheOtherChannelSilent()
        {
            byte[] file = TwoTracks(Samples(1, 0, 20, 192), Samples(2, 8, 8, 64), Samples(1, 20, 28, 160), Samples(2, 24, 16, 32));
            await using TrackingRandomAccessSource source = new(file);
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, new() { RightAudioStreamIndex = 1, Loop = true });
            int sample = 0;
            await player.AdvanceAsync(TimeSpan.FromMilliseconds(7), (frame, _) =>
            {
                AudioFrame audio = frame.Audio!;
                Assert.Equal(0, new MediaTimestamp(sample % 48, new(1, 8000)).CompareTo(audio.Timestamp!.Value));
                ReadOnlySpan<float> pcm = MemoryMarshal.Cast<byte, float>(audio.GetPlane(0).Span);
                for (int i = 0; i < audio.SamplesPerChannel; i++, sample++)
                {
                    int at = sample % 48;
                    Assert.Equal(at < 20 ? 0.5f : 0.25f, pcm[2 * i]);
                    Assert.Equal(at switch { >= 8 and < 16 => -0.5f, >= 24 and < 40 => -0.75f, _ => 0f }, pcm[2 * i + 1]);
                }
                return ValueTask.CompletedTask;
            });
            Assert.Equal(56, sample);
            Assert.Equal(1, player.LoopCount);
            Assert.Equal(TimeSpan.FromMilliseconds(1), player.Position);
        }

        [Fact]
        public async Task PairedAacMatchesTheIndividualDecodedTracks()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Metadata", "track-metadata.mp4");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            float[] left = await ReadAsync(1, null);
            float[] right = await ReadAsync(2, null);
            float[] stereo = await ReadAsync(1, 2);
            Assert.Equal(76800, left.Length);
            Assert.Equal(left.Length, right.Length);
            Assert.Equal(left.Length * 2, stereo.Length);
            for (int i = 0; i < left.Length; i++)
            {
                Assert.Equal(left[i], stereo[2 * i]);
                Assert.Equal(right[i], stereo[2 * i + 1]);
            }

            async Task<float[]> ReadAsync(int index, int? rightIndex)
            {
                await using PlaybackSession player = await engine.OpenPlaybackAsync(source,
                    new() { EnableVideo = false, AudioStreamIndex = index, RightAudioStreamIndex = rightIndex });
                using MemoryStream data = new();
                await player.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) =>
                {
                    data.Write(frame.Audio!.GetPlane(0).Span);
                    return ValueTask.CompletedTask;
                });
                return MemoryMarshal.Cast<byte, float>(data.ToArray()).ToArray();
            }
        }

        [Fact]
        public async Task IncompatibleRatesFailBeforeDeliveryAndReleaseBothDecoders()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "movie-two-audio.mkv");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, new() { EnableVideo = false, RightAudioStreamIndex = 2 });
            await Assert.ThrowsAsync<NotSupportedException>(() => player.AdvanceAsync(TimeSpan.FromSeconds(1),
                (_, _) => throw new InvalidOperationException()).AsTask());
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);
        }

        [Fact]
        public async Task IncompatibleSwitchKeepsTheRunningDecoder()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "movie-two-audio.mkv");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source, new() { EnableVideo = false });
            await player.AdvanceAsync(TimeSpan.Zero, (_, _) => throw new InvalidOperationException());
            long pending = player.AllocatedBufferBytes;
            await Assert.ThrowsAsync<NotSupportedException>(() => player.SelectStereoAudioAsync(1, 2).AsTask());
            Assert.Equal(pending, player.AllocatedBufferBytes);
            Assert.Null(player.RightAudioStream);
            int samples = 0;
            await player.AdvanceAsync(TimeSpan.FromSeconds(1), (frame, _) =>
            {
                Assert.Equal(1, frame.StreamIndex);
                samples += frame.Audio!.SamplesPerChannel;
                return ValueTask.CompletedTask;
            });
            Assert.True(samples > 0);
        }

        [Fact]
        public async Task InvalidSelectionKeepsOriginalTrackAndCancellationReleasesPendingPair()
        {
            await using TrackingRandomAccessSource source = new(TwoTracks(Samples(1, 0, 24, 192), Samples(2, 0, 24, 64)));
            await using PlaybackSession player = await engine.OpenPlaybackAsync(source);
            await Assert.ThrowsAsync<ArgumentException>(() => player.SelectStereoAudioAsync(1, 1).AsTask());
            await Assert.ThrowsAsync<ArgumentException>(() => player.SelectStereoAudioAsync(0, 2).AsTask());
            Assert.Equal(0, player.AudioStream!.StreamIndex);
            Assert.Null(player.RightAudioStream);
            await player.SelectStereoAudioAsync(0, 1);
            await player.AdvanceAsync(TimeSpan.Zero, (_, _) => throw new InvalidOperationException());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => player.AdvanceAsync(TimeSpan.FromSeconds(1),
                (_, _) => throw new InvalidOperationException(), new CancellationToken(canceled: true)).AsTask());
            await player.DisposeAsync();
            Assert.Equal(0, player.AllocatedBufferBytes);
        }

        private static byte[] TwoTracks(params byte[][] blocks) =>
            Document(Field(0x1549A966, [.. InfoFields, .. Unsigned(0x2AD7B1, 125000)]), Field(0x1654AE6B, [.. Mono(1), .. Mono(2)]),
                Cluster([Unsigned(0xE7, 0), .. blocks]));

        private static byte[] Mono(ulong number) => Field(0xAE, [.. Unsigned(0xD7, number), .. Unsigned(0x73C5, number),
            .. Unsigned(0x83, 2), .. Field(0x86, "A_PCM/INT/LIT"u8),
            .. Field(0xE1, [.. Float(0xB5, 8000), .. Unsigned(0x9F, 1), .. Unsigned(0x6264, 8)])]);

        private static byte[] Samples(byte track, short start, int count, byte value) =>
            Block(track: track, timestamp: start, payload: Enumerable.Repeat(value, count).ToArray());
    }
}
