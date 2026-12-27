// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana.Streaming.Hls
{
    internal class HlsVodAudioCursor
    {
        private readonly IIndexedPacketTimingReader reader;
        private readonly EncodedStreamInfo stream;
        private readonly long count;
        private long nextPacket;

        private HlsVodAudioCursor(IIndexedPacketTimingReader reader, EncodedStreamInfo stream, long count)
        {
            this.reader = reader;
            this.stream = stream;
            this.count = count;
        }

        internal MediaTimestamp? LastDecodeTime { get; private set; }
        internal MediaTimestamp? End { get; private set; }

        internal static HlsVodAudioCursor Create(IIndexedPacketTimingReader reader, EncodedStreamInfo stream,
            HlsCueSelection? cue, CancellationToken cancellationToken)
        {
            long count = reader.GetPacketCount(stream.StreamIndex);
            if (count == 0)
            {
                throw new NotSupportedException("The selected audio track is empty.");
            }
            HlsVodAudioCursor cursor = new(reader, stream, count);
            if (cue is not null && cue.Window.Number != 0)
            {
                cursor.SkipBefore(cue.Window.Start, cancellationToken);
            }
            return cursor;
        }

        internal async ValueTask<IndexedPacketRange> ReadWindowAsync(MediaTimestamp boundary, bool last,
            MpegTsSizeEstimator? estimator, CancellationToken cancellationToken)
        {
            long first = nextPacket;
            while (nextPacket < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ContainerPacketTiming timing = reader.GetPacketTiming(stream.StreamIndex, nextPacket, cancellationToken);
                MediaTimestamp decodeTime = AvcSegmentPlanner.DecodeTime(reader, stream.StreamIndex, nextPacket, timing, cancellationToken);
                if (!last && decodeTime.CompareTo(boundary) >= 0)
                {
                    break;
                }
                if (timing.PresentationTime != decodeTime || (LastDecodeTime.HasValue && LastDecodeTime.Value.CompareTo(decodeTime) >= 0))
                {
                    throw new NotSupportedException("Audio copy requires strictly increasing DTS equal to PTS.");
                }
                if (estimator is not null && reader is IIndexedPacketRangeReader sizes)
                {
                    int? bytes = await sizes.GetPacketSizeAsync(stream.StreamIndex, nextPacket, cancellationToken).ConfigureAwait(false);
                    estimator.AddPacket(stream.StreamIndex, bytes, decodeTime);
                }
                LastDecodeTime = decodeTime;
                if (nextPacket == count - 1 && timing.Duration is MediaDuration duration)
                {
                    MediaTimestamp origin = decodeTime.AlignToTickRate(duration.TimeBase.Denominator);
                    long ticks = new MediaTimestamp(duration.Value, duration.TimeBase)
                        .Rescale(origin.TimeBase, TimestampRounding.TowardZero).Value;
                    MediaTimestamp end = new(checked(origin.Value + ticks), origin.TimeBase);
                    End = end.Rescale(HlsClock.Transport, TimestampRounding.NearestEven);
                }
                nextPacket++;
            }
            return new(first, nextPacket - first);
        }

        private void SkipBefore(MediaTimestamp start, CancellationToken cancellationToken)
        {
            while (nextPacket < count)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ContainerPacketTiming timing = reader.GetPacketTiming(stream.StreamIndex, nextPacket, cancellationToken);
                MediaTimestamp decodeTime = AvcSegmentPlanner.DecodeTime(reader, stream.StreamIndex, nextPacket, timing, cancellationToken);
                if (decodeTime.CompareTo(start) >= 0)
                {
                    break;
                }
                nextPacket++;
            }
        }
    }
}
