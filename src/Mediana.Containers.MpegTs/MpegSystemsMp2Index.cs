// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Containers.MpegTs
{
    internal class MpegSystemsMp2Index
    {
        private readonly int streamIndex;
        private readonly Mp2FrameHeader opening;
        private readonly TimeBase clock;
        private readonly MediaDuration duration;
        private readonly long step;
        private readonly List<MpegSystemsPacket> packets = [];
        private readonly List<MpegPayloadRange[]> beforeFirstMark = [];
        private MpegFramedTimeline? timeline;

        public MpegSystemsMp2Index(MpegSystemsTrack track)
        {
            streamIndex = track.Stream.StreamIndex;
            opening = Mp2FrameHeader.Read(track.Stream.Configuration.Span);
            clock = TimeBase.Common(MpegSystemsTrack.Clock, new(1, opening.SampleRate));
            duration = new(Mp2FrameHeader.SamplesPerFrame, new(1, opening.SampleRate));
            step = MpegFramedTimeline.Ticks(duration, clock);
        }

        public int Scan(MpegPayloadMap payload, ReadOnlySpan<byte> window, long position, bool final)
        {
            int read = 0;
            while (read < window.Length)
            {
                if (window.Length - read < Mp2FrameHeader.HeaderBytes)
                {
                    if (!final) { break; }
                    throw new InvalidDataException("The last MPEG Layer II header is incomplete.");
                }
                Mp2FrameHeader header = Mp2FrameHeader.Read(window[read..]);
                if (!opening.MatchesStream(header))
                {
                    throw new NotSupportedException("MPEG Layer II changes sample rate or channel count in the program.");
                }
                if (header.FrameBytes > window.Length - read)
                {
                    if (!final) { break; }
                    throw new InvalidDataException("The last MPEG Layer II frame is truncated.");
                }
                MpegPacketMark mark = payload.TakeMark(position + read);
                MpegPayloadRange[] ranges = payload.Slice(position + read, header.FrameBytes);
                read += header.FrameBytes;
                if (timeline is null)
                {
                    if (mark.PresentationTime is not MediaTimestamp anchor)
                    {
                        beforeFirstMark.Add(ranges);
                        continue;
                    }
                    long start = checked(anchor.Rescale(clock, TimestampRounding.TowardZero).Value - beforeFirstMark.Count * step);
                    timeline = new(clock, start);
                    AppendUnmarked(timeline);
                    beforeFirstMark.Clear();
                }
                MediaTimestamp timestamp = timeline.Add(duration, mark.PresentationTime);
                packets.Add(new(streamIndex, ranges[0].Offset, ranges, header.FrameBytes, timestamp, timestamp, true, duration));
            }
            return read;
        }

        public MpegSystemsTrackIndex Complete(bool partial)
        {
            if (timeline is null)
            {
                timeline = new(clock, 0);
                AppendUnmarked(timeline);
            }
            if (packets.Count == 0)
            {
                if (partial) { throw new EndOfStreamException("No complete MPEG Layer II frame is available yet."); }
                throw new InvalidDataException("The input contains no complete MPEG Layer II frame.");
            }
            return new(packets, presentation: timeline.Presentation, framed: true);
        }

        private void AppendUnmarked(MpegFramedTimeline clockTimeline)
        {
            foreach (MpegPayloadRange[] entry in beforeFirstMark)
            {
                MediaTimestamp time = clockTimeline.Add(duration, null);
                packets.Add(new(streamIndex, entry[0].Offset, entry, entry.Sum(range => range.Length), time, time, true, duration));
            }
        }
    }
}
