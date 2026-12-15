// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    internal partial class MatroskaPacketSource
    {
        private void InitializeAudioTimeline(CancellationToken token)
        {
            if (audioTiming is null)
            {
                return;
            }
            for (int stream = 0; stream < tracks.Length; stream++)
            {
                if (!audioTiming.HasStream(stream))
                {
                    continue;
                }
                MatroskaAudioTimeline timeline = new(configurations[stream], clocks[stream]);
                int previousBlock = -1;
                long count = index.GetPacketCount(stream);
                for (long packet = 0; packet < count; packet++)
                {
                    token.ThrowIfCancellationRequested();
                    MatroskaPacketAddress address = index.Locate(stream, packet);
                    MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
                    MatroskaAudioFrameTiming audio = audioTiming.Get(stream, packet)!.Value;
                    MediaTimestamp timestamp;
                    MediaDuration? duration = null;
                    if (address.FrameIndex == 0 && block.ExtensionsIndex < 0 &&
                        (configurations[stream].FrameDuration is not null || MatroskaAudioPacketSamples.HasNativeSampleCounts(configurations[stream].Stream.Format)))
                    {
                        timestamp = clocks[stream].GetPresentationTime(index.GetClusterTimestamp(block.ClusterIndex), block.RelativeTimestamp);
                    }
                    else
                    {
                        MatroskaPacketTiming timing = GetTiming(block, address.FrameIndex, index.GetExtensions(block), packet, audio);
                        timestamp = timing.PresentationTime!.Value;
                        duration = timing.Duration;
                    }
                    timestamp = timeline.Advance(timestamp, duration, audio, address.BlockIndex == previousBlock);
                    audioTiming.SetPresentationTime(stream, packet, audio, timestamp);
                    previousBlock = address.BlockIndex;
                }
            }
        }
    }
}
