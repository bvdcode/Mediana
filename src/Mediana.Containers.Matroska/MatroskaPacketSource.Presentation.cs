// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Metadata;

namespace Mediana.Containers.Matroska
{
    internal partial class MatroskaPacketSource
    {
        private MatroskaPresentationIndex? presentation;
        private MatroskaAudioTimingIndex? audioTiming;

        public void InitializePresentation(CancellationToken token)
        {
            audioTiming = index.AudioTiming;
            InitializeAudioTimeline(token);
            presentation = MatroskaPresentationIndex.Create(index, this, configurations, token);
        }

        public AudioStreamMetadata? GetStreamMetadata(int stream)
        {
            if (audioTiming?.GetMetadata(stream) is AudioStreamMetadata metadata)
            {
                return metadata;
            }
            return GetDeclaredAudioMetadata(tracks[stream]);
        }

        internal static AudioStreamMetadata? GetDeclaredAudioMetadata(MatroskaTrack track)
        {
            if (track.Type != 2 || track.Audio is not MatroskaAudioSettings audio ||
                audio.OutputSamplingFrequency is < 1 or > int.MaxValue ||
                audio.OutputSamplingFrequency != Math.Truncate(audio.OutputSamplingFrequency) || audio.Channels > int.MaxValue)
            {
                return null;
            }
            int? precision = audio.BitDepth is > 0 and <= int.MaxValue ? (int)audio.BitDepth.Value : null;
            return new((int)audio.OutputSamplingFrequency, (int)audio.Channels, precision);
        }

        internal MediaTimestamp? GetDecodeTime(int stream, long packet, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            MatroskaPacketAddress address = index.Locate(stream, packet);
            if (configurations[stream].Stream.Kind == MediaKind.Audio && configurations[stream].FrameDuration is not null)
            {
                return GetTiming(address, packet).PresentationTime;
            }
            return presentation?.GetDecodeTime(stream, packet);
        }

        public long GetPresentationUnitCount(int stream)
        {
            EnsurePresentationStream(stream);
            return presentation!.GetCount(stream);
        }

        public ContainerVideoPresentationUnit GetPresentationUnit(int stream, long unit, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsurePresentationStream(stream);
            return presentation!.GetUnit(stream, unit);
        }

        public MediaDuration? GetPresentationDuration(int stream, long packet, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            MatroskaPacketAddress address = index.Locate(stream, packet);
            if (audioTiming?.Get(stream, packet) is MatroskaAudioFrameTiming audio)
            {
                if (audio.IsDependent)
                {
                    return new(0, new(1, audio.SampleRate));
                }
                if (audio.DiscardedSamples != 0)
                {
                    return new(audio.PresentedSamples, new(1, audio.SampleRate));
                }
            }
            return configurations[stream].Stream.Kind == MediaKind.Video ? presentation!.GetDuration(stream, packet) : GetTiming(address, packet).Duration;
        }

        internal MediaDuration? GetDefaultFrameDuration(int stream) => framePeriods[stream];

        internal bool MatchesTimestampPrecision(int stream, MediaTimestamp actual, MediaTimestamp expected) =>
            clocks[stream].MatchesTimestampPrecision(actual, expected);

        internal bool MatchesRoundedInterval(int stream, MediaTimestamp actual, MediaDuration duration, long start, long end) =>
            clocks[stream].MatchesRoundedInterval(actual, duration, start, end);

        internal MediaDuration? GetExplicitPresentationDuration(MatroskaPacketAddress address)
        {
            MatroskaIndexedBlock block = index.GetBlock(address.BlockIndex);
            if (index.GetExtensions(block)?.DurationTicks is not ulong ticks) { return null; }
            MediaDuration whole = clocks[block.StreamIndex].GetTrackDuration(ticks);
            if (block.FrameCount == 1) { return whole; }
            if (framePeriods[block.StreamIndex] is not MediaDuration period) { return null; }
            MediaTimestamp preceding = new(checked(period.Value * (block.FrameCount - 1)), period.TimeBase);
            MediaTimestamp end = new(whole.Value, whole.TimeBase);
            if (preceding.CompareTo(end) >= 0)
            { throw new InvalidDataException("The Matroska BlockDuration cannot contain its laced presentation intervals."); }
            return address.FrameIndex == block.FrameCount - 1 ? new MediaTimeRange(preceding, end).Duration : period;
        }

        private void EnsurePresentationStream(int stream)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(stream);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(stream, configurations.Length);
            if (configurations[stream].Stream.Kind != MediaKind.Video)
            { throw new ArgumentException("A video presentation index requires a video stream.", nameof(stream)); }
            if (presentation is null) { throw new InvalidOperationException("The Matroska presentation index is incomplete."); }
        }
    }
}
