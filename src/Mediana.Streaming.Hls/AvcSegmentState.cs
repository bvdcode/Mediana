// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Hls
{
    internal class AvcSegmentState(TimeBase timeBase, int maximumSegments, int firstPacket)
    {
        private readonly TimeBase timeBase = timeBase;
        private readonly int maximumSegments = maximumSegments;
        private readonly List<Mp4AvcSegment> segments = [];
        private int firstPacket = firstPacket;
        private long start;
        private long end;
        private MediaTimestamp decodeStart;
        private MediaTimestamp previousDecode;
        private long decodeDuration;

        public long End => end;

        public long Start => start;

        public MediaTimestamp PreviousDecode => previousDecode;

        public MediaTimestamp EndDecodeTime => new(checked(previousDecode.Value + decodeDuration), previousDecode.TimeBase);

        public void StartSegment(int packet, MediaTimestamp presentation, MediaTimestamp decode)
        {
            firstPacket = packet;
            start = presentation.Value;
            end = start;
            decodeStart = decode;
        }

        public void MoveToNext(int packet, MediaTimestamp presentation, MediaTimestamp decode)
        {
            if (end > presentation.Value)
            {
                throw new NotSupportedException("Video presentation intervals overlap an IDR segment boundary.");
            }
            Close(packet, presentation.Value, decode);
            StartSegment(packet, presentation, decode);
        }

        public void Include(MediaTimestamp presentation, long displayDuration, long decodeDuration, MediaTimestamp decode)
        {
            if (presentation.Value < start)
            {
                throw new NotSupportedException("A leading picture precedes its IDR segment presentation start.");
            }
            end = Math.Max(end, checked(presentation.Value + displayDuration));
            previousDecode = decode;
            this.decodeDuration = decodeDuration;
        }

        public void Close(int exclusivePacket, long presentationEnd, MediaTimestamp decodeEnd)
        {
            if (segments.Count >= maximumSegments)
            {
                throw new NotSupportedException("The video segment count exceeds the configured limit.");
            }
            segments.Add(new(segments.Count, firstPacket, exclusivePacket - firstPacket, new(start, timeBase),
                new(checked(presentationEnd - start), timeBase), decodeStart, decodeEnd));
        }

        public Mp4AvcSegment[] ToArray() => segments.ToArray();
    }
}
