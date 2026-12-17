// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Containers;
using Mediana.Containers.Matroska;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Streaming.Hls;

namespace Mediana.Tests
{
    public class HlsCueAudioSizeTests
    {
        [Fact]
        public async Task CueEstimatesIncludeCopyFramingAndTheSelectedAacPacketBudgetWithoutOpeningAudio()
        {
            string file = Path.Combine(AppContext.BaseDirectory, "Data", "Matroska", "avc-aac-attachment.mkv");
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using TrackingRandomAccessSource source = new(await File.ReadAllBytesAsync(file));
            await using (IContainerCueIndex index = await MatroskaReader.OpenCueIndexAsync(source, allocator, 0))
            {
                source.Reads.Clear();
                TimeBase clock = new(1, 48000);
                MediaTimeRange presentation = new(new(0, clock), index.End.Rescale(clock, TimestampRounding.NearestEven));
                AudioFormat pcm = new(48000, AudioSampleFormat.Float32, AudioStorageLayout.Interleaved, "front-center");
                HlsDeferredVodPlan video = await HlsVodPlanner.CreateDeferredAsync(index, allocator);
                HlsDeferredVodPlan copy = await HlsVodPlanner.CreateDeferredAsync(index, allocator, new() { AudioStreamIndex = 1 });
                HlsDeferredVodPlan low = Encode(64000, HlsTrackMode.Encode);
                HlsDeferredVodPlan high = Encode(128000, HlsTrackMode.Automatic);
                Assert.True(copy.EstimateMaximumSizeFromCues() > video.EstimateMaximumSizeFromCues());
                Assert.True(high.EstimateMaximumSizeFromCues() > low.EstimateMaximumSizeFromCues());
                Assert.Empty(source.Reads);
                foreach (HlsDeferredVodPlan plan in new[] { copy, low, high })
                {
                    long projected = plan.EstimateSizeFromCues(0).EstimatedMaximumBytes!.Value;
                    long verified = (await plan.EstimateSizeAsync(0)).MaximumBytes!.Value;
                    HlsMediaSegment written = await plan.WriteSegmentAsync(0, Stream.Null);
                    Assert.InRange(written.ByteLength, 188, verified);
                    Assert.True(projected >= verified);
                }

                HlsDeferredVodPlan Encode(int bitRate, HlsTrackMode mode) =>
                    HlsVodPlanner.CreateDeferred(index, allocator, new()
                    {
                        AudioMode = mode,
                        AudioEncoding = new(1, new AacDecoderFactory(), pcm, presentation, new() { BitRate = bitRate })
                        {
                            FillGapsWithSilence = true
                        }
                    });
            }
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
