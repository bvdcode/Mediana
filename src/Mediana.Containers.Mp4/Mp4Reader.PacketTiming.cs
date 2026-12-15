// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.Mp4
{
    public partial class Mp4Reader
    {
        public MediaTimestamp? FindPacketTimeAtOrAfter(int streamIndex, MediaTimestamp target,
            CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ValidateIndexedStream(streamIndex);
                cancellationToken.ThrowIfCancellationRequested();
                Mp4LinearTimeline timeline = timelines[streamIndex];
                Int128 start = timeline.UnmapCeiling(target);
                IMp4SampleIndex table = sampleTables[streamIndex];
                IMp4SampleCursor cursor = table.CreateCursor();
                long? first = null;
                while (cursor.HasSample)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Mp4SampleLocation sample = cursor.Current;
                    // Even a negative composition offset cannot move a later sample below this bound.
                    if (first is long best && sample.DecodeTime - table.DecodeTimeLeadTicks >= best)
                    {
                        break;
                    }
                    if (sample.PresentationTime >= start && (first is null || sample.PresentationTime < first))
                    {
                        first = sample.PresentationTime;
                        if (first == start)
                        {
                            break;
                        }
                    }
                    cursor.Advance(sample);
                }
                return first is long time ? timeline.Map(time) : null;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(packetIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(packetIndex, int.MaxValue);
            Mp4SampleInfo sample = GetSampleInfo(streamIndex, (int)packetIndex, cancellationToken);
            return new(sample.PresentationTime, sample.DecodeTime, sample.Duration, sample.IsSync);
        }
    }
}
