// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Formats;

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaPacketTiming(MediaTimestamp? PresentationTime,
        MediaDuration? Duration, bool IsKeyFrame, long? StoredPresentationNanoseconds)
    {
        public static MatroskaPacketTiming Create(MatroskaTrackClock clock, ulong clusterTimestamp, short relativeTimestamp,
            int frameIndex, int frameCount, bool blockKeyFrame, MatroskaCodecConfiguration configuration, MediaDuration? period,
            ulong? durationTicks, long? discardPadding, in MatroskaAudioFrameTiming? audio, MatroskaAudioTimeline? timeline = null)
        {
            MediaTimestamp? pts = null;
            if (frameIndex == 0)
            {
                pts = clock.GetPresentationTime(clusterTimestamp, relativeTimestamp);
            }
            else if (audio is MatroskaAudioFrameTiming known)
            {
                pts = clock.GetPresentationTime(clusterTimestamp, relativeTimestamp,
                    new(known.PrecedingSamples, new(1, known.SampleRate)));
            }
            else if (period is MediaDuration step)
            {
                if (step.Value > long.MaxValue / frameIndex)
                {
                    throw new NotSupportedException("The Matroska contiguous frame offset exceeds the supported duration range.");
                }
                MediaDuration offset = new(step.Value * frameIndex, step.TimeBase);
                pts = clock.GetPresentationTime(clusterTimestamp, relativeTimestamp, offset);
            }
            MediaDuration? duration = frameCount == 1 && durationTicks is ulong ticks ? clock.GetTrackDuration(ticks) : period;
            long? stored = pts?.Value;
            if (audio is MatroskaAudioFrameTiming exact)
            {
                if (exact.PresentationTime.TimeBase != default)
                {
                    pts = exact.PresentationTime;
                }
                bool packetPadding = discardPadding is not (null or 0) &&
                    configuration.Stream.Format == StreamFormats.Mp3;
                duration = new(packetPadding ? exact.Samples : exact.PresentedSamples, new(1, exact.SampleRate));
                if (durationTicks is ulong declared && exact.IsFinalFrameSetInBlock &&
                    !MatroskaAudioPacketSamples.HasNativeSampleCounts(configuration.Stream.Format) &&
                    !packetPadding)
                {
                    MediaDuration whole = clock.GetTrackDuration(declared);
                    MediaTimestamp start = new(exact.PrecedingSamples, new(1, exact.SampleRate));
                    MediaTimestamp finish = new(whole.Value, whole.TimeBase);
                    if (finish.CompareTo(start) < 0)
                    { throw new InvalidDataException("The Matroska BlockDuration ends before its last laced audio frame."); }
                    MediaTimestamp aligned = finish.Rescale(start.TimeBase, TimestampRounding.NearestEven);
                    long samples = aligned.Value - exact.PrecedingSamples;
                    if (samples > exact.Samples && clock.MatchesTimestampPrecision(finish,
                        new((long)exact.PrecedingSamples + exact.Samples, start.TimeBase)))
                    {
                        samples = exact.Samples;
                    }
                    duration = exact.PrecedingSamples == 0 && aligned == finish && samples == aligned.Value
                        ? whole : new(samples, start.TimeBase);
                }
                if (timeline is not null)
                {
                    pts = timeline.Advance(pts!.Value, duration, exact, frameIndex != 0);
                }
            }
            bool keyFrame = audio is MatroskaAudioFrameTiming indexedAudio && configuration.FrameDuration is null ? !indexedAudio.IsDependent :
                blockKeyFrame;
            return new(pts, duration, keyFrame, stored);
        }
    }
}
