// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.MpegTs
{
    internal static class MpegSystemsMp2Index
    {
        public static async ValueTask<MpegSystemsTrackIndex> BuildAsync(MpegPayloadMap payload, MpegSystemsTrack track,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            Mp2FrameHeader opening = Mp2FrameHeader.Read(track.Stream.Configuration.Span);
            TimeBase clock = TimeBase.Common(MpegSystemsTrack.Clock, new(1, opening.SampleRate));
            MediaDuration duration = new(Mp2FrameHeader.SamplesPerFrame, new(1, opening.SampleRate));
            long step = MpegFramedTimeline.Ticks(duration, clock);
            List<MpegSystemsPacket> packets = [];
            List<MpegPayloadRange[]> beforeFirstMark = [];
            MpegFramedTimeline? timeline = null;
            using WritableMediaBuffer work = allocator.Allocate(16 * 1024);
            long offset = 0;
            long windowStart = 0;
            int valid = 0;
            while (offset < payload.Length)
            {
                token.ThrowIfCancellationRequested();
                int relative = checked((int)(offset - windowStart));
                if (relative > valid - Mp2FrameHeader.HeaderBytes)
                {
                    valid = await payload.ReadWindowAsync(offset, work.Memory, token).ConfigureAwait(false);
                    windowStart = offset;
                    relative = 0;
                }
                if (valid - relative < Mp2FrameHeader.HeaderBytes)
                {
                    throw new InvalidDataException("The last MPEG Layer II header is incomplete.");
                }
                Mp2FrameHeader header = Mp2FrameHeader.Read(work.Span[relative..valid]);
                if (!opening.MatchesStream(header))
                {
                    throw new NotSupportedException("MPEG Layer II changes sample rate or channel count in the program.");
                }
                if (header.FrameBytes > payload.Length - offset)
                {
                    throw new InvalidDataException("The last MPEG Layer II frame is truncated.");
                }
                MpegPacketMark mark = payload.TakeMark(offset);
                MpegPayloadRange[] ranges = payload.Slice(offset, header.FrameBytes);
                offset += header.FrameBytes;
                if (timeline is null)
                {
                    if (mark.PresentationTime is not MediaTimestamp anchor)
                    {
                        beforeFirstMark.Add(ranges);
                        continue;
                    }
                    long start = checked(anchor.Rescale(clock, TimestampRounding.TowardZero).Value - beforeFirstMark.Count * step);
                    timeline = new(clock, start);
                    AppendUnmarked(beforeFirstMark, packets, timeline, duration, track.Stream.StreamIndex);
                    beforeFirstMark.Clear();
                }
                MediaTimestamp timestamp = timeline.Add(duration, mark.PresentationTime);
                packets.Add(new(track.Stream.StreamIndex, ranges[0].Offset, ranges, header.FrameBytes, timestamp, timestamp, true, duration));
            }
            if (timeline is null)
            {
                timeline = new(clock, 0);
                AppendUnmarked(beforeFirstMark, packets, timeline, duration, track.Stream.StreamIndex);
            }
            return new(packets, presentation: timeline.Presentation, framed: true);
        }

        private static void AppendUnmarked(List<MpegPayloadRange[]> ranges, List<MpegSystemsPacket> packets,
            MpegFramedTimeline timeline, MediaDuration duration, int streamIndex)
        {
            foreach (MpegPayloadRange[] entry in ranges)
            {
                MediaTimestamp time = timeline.Add(duration, null);
                packets.Add(new(streamIndex, entry[0].Offset, entry, entry.Sum(range => range.Length), time, time, true, duration));
            }
        }
    }
}
