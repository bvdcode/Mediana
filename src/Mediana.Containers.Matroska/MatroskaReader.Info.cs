// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Matroska
{
    public partial class MatroskaReader
    {
        internal static ContainerInfo CreateInfo(MatroskaSegmentMetadata metadata, IReadOnlyList<MatroskaTrack> tracks,
            MatroskaPacketIndex? index, string documentType)
        {
            MatroskaSegmentInfo info = metadata.Info;
            MediaDuration? declared = info.Duration is double ticks ? MatroskaTrackClock.GetSegmentDuration(ticks, info.TimestampScale) : null;
            MediaDateTimeTag[] dates = [];
            if (info.DateNanoseconds is long nanoseconds)
            {
                DateTime epoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                long calendarTicks = decimal.ToInt64(decimal.Round(nanoseconds / 100m, 0, MidpointRounding.ToEven));
                dates = [new("matroska", "DateUTC", epoch.AddTicks(calendarTicks), "Segment/Info")];
            }
            ContainerStreamInfo[] streams = new ContainerStreamInfo[tracks.Count];
            for (int stream = 0; stream < tracks.Count; stream++)
            {
                MatroskaTrack track = tracks[stream];
                MediaTag[] tags = track.Labels.Name is string name ?
                    [new("matroska", "Name", name, sourcePath: "Segment/Tracks/TrackEntry")] : [];
                ContainerPacketIndexInfo? packetIndex = null;
                if (index is not null)
                {
                    long count = index.GetPacketCount(stream);
                    MediaDuration? duration = count == 0 ? new(0, MatroskaTrackClock.TimeBase) : null;
                    packetIndex = new(count, index.GetPayloadBytes(stream), duration);
                }
                FrameRate? nominalRate = track.Type == 1 &&
                    track.Timing.DefaultDurationNanoseconds is ulong period && period != 0
                    ? new(1_000_000_000, period) : null;
                streams[stream] = new(stream, null, tags, packetIndex,
                    track.Labels.LanguageBcp47 ?? track.Labels.Language, null, null, nominalRate, ReadPcmBitRate(track));
            }
            return new(documentType, declared, metadata.Tags, streams, dates);
        }

        private static long? ReadPcmBitRate(MatroskaTrack track)
        {
            if (track.CodecId is not ("A_PCM/INT/LIT" or "A_PCM/INT/BIG" or "A_PCM/FLOAT/IEEE") ||
                track.Audio is not MatroskaAudioSettings audio || audio.BitDepth is not (8 or 16 or 24 or 32 or 64) ||
                audio.SamplingFrequency is < 1 or > int.MaxValue || audio.SamplingFrequency != Math.Truncate(audio.SamplingFrequency))
            {
                return null;
            }
            Int128 rate = (Int128)(int)audio.SamplingFrequency * audio.Channels * audio.BitDepth.Value;
            return rate > 0 && rate <= long.MaxValue ? (long)rate : null;
        }
    }
}
