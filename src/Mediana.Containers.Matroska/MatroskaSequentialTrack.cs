// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Metadata;
using Mediana.Core.Timing;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaSequentialTrack
    {
        private readonly MatroskaTrackClock clock;
        private readonly MediaDuration? defaultPeriod;
        private MatroskaAudioTimeline? timeline;
        private long packets;

        public MatroskaSequentialTrack(MatroskaTrack track, MatroskaCodecConfiguration configuration,
            ulong scale, MatroskaIndexTable<MatroskaAudioFrameTiming> lace, CancellationToken token)
        {
            Track = track;
            Configuration = configuration;
            AdditionLimit = track.MaximumBlockAdditionId;
            clock = new(scale, track.Timing);
            defaultPeriod = configuration.GetPeriod(track.Timing);
            if (MatroskaAudioTimingBuilder.RequiresTiming(configuration))
            {
                Audio = new(configuration, track, lace, token);
                if (!MatroskaCodecReader.UsesMpegAudioHeader(configuration.Stream.Format))
                {
                    timeline = new(configuration, clock);
                }
            }
        }

        public MatroskaTrack Track { get; }
        public MatroskaCodecConfiguration Configuration { get; private set; }
        public bool NeedsFirstFrame => Audio is not null && timeline is null;
        public MatroskaAudioTimingBuilder? Audio { get; }
        public ulong AdditionLimit { get; private set; }
        public bool ReportedImplicitAddition { get; set; }

        public AudioStreamMetadata? Metadata => Audio?.Metadata ?? MatroskaPacketSource.GetDeclaredAudioMetadata(Track);

        public void ValidateMpegFrame(ReadOnlySpan<byte> frame)
        {
            if (timeline is null)
            {
                Configuration = Audio!.Configuration;
                timeline = new(Configuration, clock);
            }
            Configuration.ValidatePacket(frame);
        }

        public void BeginBlock(MatroskaBlockRules rules, in MatroskaBlockHeader header, in MatroskaBlockGroup group)
        {
            if (header.IsSimpleBlock)
            {
                rules.ValidateFrameCount(Track, packets, header);
            }
            else
            {
                AdditionLimit = rules.Validate(Track, packets, AdditionLimit, header, group.Extensions);
            }
            if ((!header.IsSimpleBlock || header.IsInvisible) &&
                MatroskaBlockRules.UnsupportedPacketSemantics(Configuration.Stream, header.Flags,
                    header.IsSimpleBlock ? null : group.Extensions) is string reason)
            {
                throw new NotSupportedException(reason);
            }
            packets += header.FrameCount;
        }

        public MatroskaPacketTiming GetTiming(ulong timestamp, in MatroskaBlockHeader header, in MatroskaBlockGroup group,
            int frameIndex, in MatroskaAudioFrameTiming? audio)
        {
            MatroskaPacketTiming timing = MatroskaPacketTiming.Create(clock, timestamp, header.RelativeTimestamp, frameIndex,
                header.FrameCount, header.IsKeyFrame ?? !group.HasReferences, Configuration, Configuration.FrameDuration ?? defaultPeriod,
                header.IsSimpleBlock ? null : group.Extensions, audio);
            if (audio is MatroskaAudioFrameTiming samples)
            {
                MediaTimestamp pts = timeline!.Advance(timing.PresentationTime!.Value, timing.Duration, samples, frameIndex != 0);
                return timing with { PresentationTime = pts };
            }
            return timing;
        }
    }
}
