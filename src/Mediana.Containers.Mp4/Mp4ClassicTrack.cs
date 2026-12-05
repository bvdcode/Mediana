// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers.Mp4
{
    internal class Mp4ClassicTrack(Mp4TrackDefinition definition)
    {
        private readonly List<Mp4ClassicSample> samples = [];
        private MediaTimestamp? origin;
        private long firstDecode;
        private long lastDecode;
        private long firstPresentation = long.MaxValue;
        private long lastPresentationEnd = long.MinValue;
        private long priming;
        private long padding;

        public Mp4TrackDefinition Definition => definition;
        public TimeBase Clock { get; } = definition is Mp4AudioTrackDefinition audio ? new(1, audio.Configuration.SampleRate) : definition.TimeBase;
        public long MediaDuration => checked(lastDecode - firstDecode + samples[^1].Duration);
        public long Start => checked(firstPresentation + priming);
        public long End => checked(lastPresentationEnd - padding);
        public long MediaStart => checked(Start - firstDecode);
        public string? Language { get; set; }
        public int SampleCount => samples.Count;

        public void SetTrim(int leading, int trailing)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(leading);
            ArgumentOutOfRangeException.ThrowIfNegative(trailing);
            if (definition is not Mp4AudioTrackDefinition audio) { throw new ArgumentException("Trimming requires an audio track."); }
            TimeBase clock = new(1, audio.Configuration.SampleRate);
            priming = Ticks(new(leading, clock));
            padding = Ticks(new(trailing, clock));
        }

        public void Add(MediaPacket packet, long offset)
        {
            long dts = Position(packet.DecodeTime ?? throw new InvalidDataException("MP4 samples require decode timestamps."));
            if (samples.Count == 0) { firstDecode = dts; }
            long pts = Position(packet.PresentationTime ?? throw new InvalidDataException("MP4 samples require presentation timestamps."));
            MediaDuration duration = packet.Duration ?? throw new InvalidDataException("MP4 samples require durations.");
            uint ticks = checked((uint)Ticks(new(duration.Value, duration.TimeBase)));
            if (ticks == 0) { throw new InvalidDataException("An MP4 sample must have a positive duration."); }
            if (samples.Count != 0 && checked(lastDecode + samples[^1].Duration) != dts)
            { throw new InvalidDataException("The MP4 track has a discontinuous decode timeline."); }
            lastDecode = dts;
            firstPresentation = Math.Min(firstPresentation, pts);
            lastPresentationEnd = Math.Max(lastPresentationEnd, checked(pts + ticks));
            bool sync = definition.Stream.Kind == MediaKind.Audio || (packet.IsKeyFrame ?? throw new InvalidDataException("Missing video sync flag."));
            samples.Add(new(offset, packet.Data.Length, ticks, checked((int)(pts - dts)), sync));
        }

        public long MovieTicks(long value) => new MediaTimestamp(value, Clock)
            .Rescale(Mp4ClassicHeader.MovieClock, TimestampRounding.NearestEven).Value;

        private long Position(MediaTimestamp time)
        {
            if (origin is not MediaTimestamp first)
            {
                origin = time;
                return time.Rescale(Clock, TimestampRounding.NearestEven).Value;
            }
            TimeBase common = TimeBase.Common(first.TimeBase, time.TimeBase);
            long delta = checked(time.Rescale(common, TimestampRounding.TowardZero).Value - first.Rescale(common, TimestampRounding.TowardZero).Value);
            return checked(firstDecode + Ticks(new(delta, common)));
        }

        private long Ticks(MediaTimestamp time)
        {
            MediaTimestamp scaled = time.Rescale(Clock, TimestampRounding.TowardZero);
            if (scaled != time) { throw new InvalidDataException("MP4 sample time is not representable in its track clock."); }
            return scaled.Value;
        }

        public void WriteTables(Mp4BoxWriter writer, long payloadOffset, CancellationToken token)
        {
            WriteRuns(writer, "stts", 0, sample => sample.Duration, token);
            if (samples.Any(sample => sample.CompositionOffset != 0))
            {
                WriteRuns(writer, "ctts", 1u << 24, sample => unchecked((uint)sample.CompositionOffset), token);
            }
            int table = writer.Full("stsc");
            writer.UInt32(1);
            writer.UInt32(1);
            writer.UInt32(1);
            writer.UInt32(1);
            writer.End(table);
            table = writer.Full("stsz");
            writer.UInt32(0);
            writer.UInt32((uint)samples.Count);
            foreach (Mp4ClassicSample sample in samples) { writer.UInt32((uint)sample.Bytes); }
            writer.End(table);
            table = writer.Full("co64");
            writer.UInt32((uint)samples.Count);
            foreach (Mp4ClassicSample sample in samples) { writer.UInt64(checked((ulong)(payloadOffset + sample.Offset))); }
            writer.End(table);
            if (definition.Stream.Kind == MediaKind.Video)
            {
                table = writer.Full("stss");
                writer.UInt32((uint)samples.Count(sample => sample.Sync));
                for (int i = 0; i < samples.Count; i++)
                {
                    if (samples[i].Sync) { writer.UInt32((uint)i + 1); }
                }
                writer.End(table);
            }
        }

        private void WriteRuns(Mp4BoxWriter writer, string type, uint flags, Func<Mp4ClassicSample, uint> select, CancellationToken token)
        {
            int table = writer.Full(type, flags);
            int countPosition = writer.Position;
            writer.UInt32(0);
            uint runs = 0;
            for (int i = 0; i < samples.Count;)
            {
                token.ThrowIfCancellationRequested();
                uint value = select(samples[i]);
                int first = i++;
                while (i < samples.Count && select(samples[i]) == value) { i++; }
                writer.UInt32((uint)(i - first));
                writer.UInt32(value);
                runs++;
            }
            writer.SetUInt32(countPosition, runs);
            writer.End(table);
        }
    }
}
