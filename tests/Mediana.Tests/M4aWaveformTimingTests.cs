// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Containers.Mp4;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Processing.Audio;

namespace Mediana.Tests
{
    public class M4aWaveformTimingTests
    {
        [Theory]
        [InlineData("jitter", 2, 1024, 1025, 1023, 19200)]
        [InlineData("gap", 4, 3072, 5824, 1024, 24000)]
        public async Task WaveformRespectsAacTimingAndEditList(string fixture, int packet,
            int editedPts, int duration, int nextDuration, int editedLength)
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Aac", $"waveform-{fixture}.m4a"));
            await using TrackingRandomAccessSource source = new(data);
            Mp4ReadOptions options = new() { TimestampMode = Mp4TimestampMode.LinearMovie };
            MediaBufferAllocator allocator = new(512 * 1024);
            TimeBase clock = new(1, 48000);
            await using (Mp4Reader mp4 = await Mp4Reader.OpenAsync(source, allocator, options))
            {
                Assert.Equal(new MediaTimestamp(-1024, clock), mp4.GetSampleInfo(0, 0).PresentationTime);
                Mp4SampleInfo first = mp4.GetSampleInfo(0, packet);
                Mp4SampleInfo next = mp4.GetSampleInfo(0, packet + 1);
                Assert.Equal(new MediaTimestamp(editedPts, clock), first.PresentationTime);
                Assert.Equal(new MediaDuration(duration, clock), first.Duration);
                Assert.Equal(new MediaTimestamp(editedPts + duration, clock), next.PresentationTime);
                Assert.Equal(new MediaDuration(nextDuration, clock), next.Duration);
                Assert.Equal(new MediaDuration(768, clock), mp4.GetSampleInfo(0, (int)mp4.GetPacketCount(0) - 1).Duration);
            }
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new Mp4ReaderFactory(options))
                .AddAudioDecoder(new AacDecoderFactory()).Build();
            await using ContainerSession container = await engine.OpenContainerAsync(source);
            MediaTimeRange range = Assert.IsType<MediaTimeRange>(container.GetPresentationRange(0));
            Assert.Equal(new MediaTimestamp(0, clock), range.Start);
            Assert.Equal(new MediaTimestamp(editedLength, clock), range.End);
            await using AudioSession audio = engine.OpenAudio(container, 0);
            await using AudioWaveformReader waveform = new(audio.ReadFrameAsync, [1], new AudioWaveformOptions(400, 1)
            {
                PresentationRange = range,
                SampleFormat = AudioSampleFormat.Signed16,
                Resampling = new AudioResampleOptions { BoundaryMode = AudioBoundaryMode.Reflect }
            }, allocator);
            int sample = 0;
            while (await waveform.ReadLevelAsync() is AudioLevel level)
            {
                Assert.Equal(sample, level.StartSample);
                Assert.Equal(1, level.SampleCount);
                Assert.Equal(new MediaTimestamp(sample, new(1, 400)), level.Timestamp);
                if (sample is >= 50 and < 60)
                {
                    if (fixture == "gap")
                    {
                        Assert.Equal(0, level.Peak);
                    }
                    else
                    {
                        Assert.True(level.Peak > 0.01);
                    }
                }
                sample++;
            }
            Assert.Equal(editedLength / 120, sample);
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
