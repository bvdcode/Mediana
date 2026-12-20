// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats;

namespace Mediana.Tests
{
    public class DecoderRegistrationTests
    {
        [Fact]
        public void RegistersTheStreamingAndFrameDecoderCatalogWithoutOtherModules()
        {
            MediaEngineBuilder builder = new();
            Assert.Same(builder, builder.AddAudioVideoDecoders());
            MediaEngine engine = builder.Build();
            MediaEngine streaming = MediaCatalog.Streaming(null);
            Assert.NotEmpty(engine.AudioDecoderImplementations);
            Assert.NotEmpty(engine.VideoDecoderImplementations);
            Assert.Equal(streaming.AudioDecoderImplementations, engine.AudioDecoderImplementations);
            Assert.Equal(streaming.VideoDecoderImplementations, engine.VideoDecoderImplementations);
            Assert.Equal(MediaCatalog.Preview(null).VideoDecoderImplementations, engine.VideoDecoderImplementations);
            Assert.Empty(engine.ContainerImplementations);
            Assert.Empty(engine.ImageDecoderImplementations);
            Assert.Empty(engine.StreamMetadataReaderImplementations);
        }

        [Fact]
        public void PreservesCustomDecodersAndRejectsConflictsBeforeAddingEitherGroup()
        {
            FixtureDecoderFactory custom = new();
            MediaEngineBuilder builder = new MediaEngineBuilder().AddVideoDecoder(custom);
            MediaEngine snapshot = builder.Build();
            MediaEngine combined = builder.AddAudioVideoDecoders().Build();
            Assert.Contains(custom.ImplementationId, combined.VideoDecoderImplementations);
            Assert.Equal(custom.ImplementationId, Assert.Single(snapshot.VideoDecoderImplementations));
            Assert.Empty(snapshot.AudioDecoderImplementations);

            string conflict = combined.VideoDecoderImplementations[^1];
            MediaEngineBuilder conflicting = new MediaEngineBuilder().AddVideoDecoder(new FixtureDecoderFactory(conflict));
            Assert.Throws<ArgumentException>(() => conflicting.AddAudioVideoDecoders());
            MediaEngine unchanged = conflicting.Build();
            Assert.Empty(unchanged.AudioDecoderImplementations);
            Assert.Equal(conflict, Assert.Single(unchanged.VideoDecoderImplementations));
        }

        [Fact]
        public async Task PlaybackUsesTheCallersContainerAndBufferBudgetPerSession()
        {
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new MpegPsReaderFactory())
                .AddAudioVideoDecoders()
                .Build();
            await using TrackingRandomAccessSource source = await PlaybackTestData.OpenSourceAsync();
            MediaOpenOptions small = new() { BufferBudgetBytes = 1 };
            MediaMemoryLimitException error = await Assert.ThrowsAsync<MediaMemoryLimitException>(async () =>
                await engine.OpenPlaybackAsync(source, inputOptions: small));
            Assert.Equal(small.BufferBudgetBytes, error.LimitBytes);

            MediaOpenOptions normal = new() { BufferBudgetBytes = 16 * 1024 * 1024 };
            await using PlaybackSession playback = await engine.OpenPlaybackAsync(source, inputOptions: normal);
            int pictures = 0;
            int samples = 0;
            await playback.AdvanceAsync(TimeSpan.FromSeconds(2), (frame, _) =>
            {
                Assert.InRange(playback.AllocatedBufferBytes, 1, normal.BufferBudgetBytes);
                if (frame.Video is not null) { pictures++; }
                if (frame.Audio is AudioFrame audio) { samples += audio.SamplesPerChannel; }
                return ValueTask.CompletedTask;
            });
            Assert.Equal(30, pictures);
            Assert.Equal(46 * 1152, samples);
        }

        [Fact]
        public void DecoderWarningsStayWithTheRegisteringBuilder()
        {
            EncodedStreamInfo stream = new(0, MediaKind.Audio, "aac", StreamFormats.Aac, new(1, 44100),
                Convert.FromHexString("12100000000000000000000000000000"));
            List<string> warnings = [];
            MediaEngine engine = new MediaEngineBuilder().AddAudioVideoDecoders(warnings.Add).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            using IMediaCodec<MediaPacket, AudioFrame> decoder = engine.GetAudioDecoderFactory(stream).Create(stream, allocator);
            Assert.Contains("zero padding", Assert.Single(warnings), StringComparison.Ordinal);
            MediaEngine other = new MediaEngineBuilder().AddAudioVideoDecoders().Build();
            using IMediaCodec<MediaPacket, AudioFrame> second = other.GetAudioDecoderFactory(stream).Create(stream, allocator);
            Assert.Single(warnings);
        }
    }
}
