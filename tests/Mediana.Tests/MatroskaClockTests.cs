// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;
using static Mediana.Tests.MatroskaIndexTestData;
using static Mediana.Tests.MatroskaMetadataTestData;
using static Mediana.Tests.MatroskaReaderTestData;

namespace Mediana.Tests
{
    public class MatroskaClockTests
    {
        [Theory]
        [InlineData(1, 333000000, true)]
        [InlineData(1, 334000000, true)]
        [InlineData(1, 335000000, false)]
        [InlineData(0.5, 333500000, true)]
        [InlineData(0.5, 333000000, true)]
        [InlineData(0.5, 334000000, false)]
        public void AudioContinuityUsesTheDeclaredTrackTickPrecision(double trackScale, long nanoseconds, bool matches)
        {
            MatroskaTrackClock clock = new(1000000, new(trackScale, null, 0, 0));
            Assert.Equal(matches, clock.MatchesTimestampPrecision(new(nanoseconds, MatroskaTrackClock.TimeBase), new(1, new(1, 3))));
            Assert.Equal(matches, clock.MatchesTimestampPrecision(new(-nanoseconds, MatroskaTrackClock.TimeBase), new(-1, new(1, 3))));
        }

        [Fact]
        public async Task FixedAudioPacketsRemoveRoundingAndKeepDiscontinuitiesDuringIndexedReads()
        {
            short[] stored = [0, 21, 43, 80, 101, 123];
            int[] samples = [0, 1024, 2048, 3840, 4864, 5888];
            byte[] configuration = AacConfiguration.Create(48000, 1).ToAudioSpecificConfig();
            byte[] cluster = Cluster([Unsigned(0xE7, 0), .. stored.Select(time => Block(timestamp: time))]);
            byte[] document = Document(Field(0x1549A966, InfoFields), MatroskaPacketTestData.Data(configuration), cluster);
            MediaBufferAllocator allocator = new(131072);
            await using EbmlElementTestSource source = new(document);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                for (int packet = stored.Length - 1; packet >= 0; packet--)
                {
                    MediaTimestamp expected = new(samples[packet], new(1, 48000));
                    Assert.Equal(expected, reader.GetPacketTiming(0, packet).PresentationTime);
                    using MediaPacket payload = await reader.ReadPacketAtAsync(0, packet);
                    Assert.Equal(expected, payload.PresentationTime);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(44100)]
        [InlineData(48000)]
        [InlineData(64000)]
        [InlineData(96000)]
        public async Task CodecDelayBetweenClockTicksKeepsExactAudioStepsAndPreservesGaps(int rate)
        {
            const int codecDelay = 333333;
            const int samples = 1024;
            TimeBase milliseconds = new(1, 1000);
            TimeBase nanoseconds = new(1, 1_000_000_000);
            byte[] configuration = AacConfiguration.Create(rate, 1).ToAudioSpecificConfig();
            byte[] track = Field(0xAE, [.. TrackFields(), .. Field(0xE1, [.. Float(0xB5, rate), .. Unsigned(0x9F, 1)]),
                .. Unsigned(0x56AA, codecDelay), .. Field(0x63A2, configuration)]);
            short[] times = Enumerable.Range(0, 10).Select(i => (short)(i * samples * 1000 / rate + (i >= 5 ? 20 : 0))).ToArray();
            byte[] cluster = Cluster([Unsigned(0xE7, 0), .. times.Select(time => Block(timestamp: time))]);
            byte[] data = Document(Field(0x1549A966, InfoFields), Field(0x1654AE6B, track), cluster);
            MediaBufferAllocator allocator = new(131072);
            await using EbmlElementTestSource source = new(data);
            await using (MatroskaReader reader = await MatroskaReader.OpenAsync(source, allocator))
            {
                MediaTimestamp origin = default;
                for (int i = 0; i < times.Length; i++)
                {
                    using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                    MediaTimestamp time = packet.PresentationTime!.Value;
                    if (i is 0 or 5)
                    {
                        origin = time;
                        long declared = new MediaTimestamp(times[i], milliseconds).Rescale(nanoseconds, TimestampRounding.TowardZero).Value - codecDelay;
                        Assert.Equal(new MediaTimestamp(declared, nanoseconds), time.Rescale(nanoseconds, TimestampRounding.NearestEven));
                    }
                    Assert.Equal(0, time.TimeBase.Denominator % rate);
                    Assert.Equal(origin.Value + (long)(i % 5) * samples * (time.TimeBase.Denominator / rate), time.Value);
                    Assert.Equal(time, reader.GetPacketTiming(0, i).PresentationTime);
                }
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public Task SegmentDurationUsesExactFloatScaleAndNearestEvenNanoseconds() => MatroskaClockTestInput.VerifySegmentDurationsAsync();

        [Fact]
        public Task CompleteClockExpressionsMatchIndependentExactRationalVectors() => MatroskaClockTestInput.VerifyReferencesAsync();

        [Fact]
        public Task InvalidScalesAndUninitializedOffsetTimeBasesAreRejected() => MatroskaClockTestInput.VerifyInvalidAsync();

        [Fact]
        public void UnitScalePacketClockHasNoWarmedHeapAllocation() => MatroskaClockTestInput.VerifyAllocation();
    }
}
