// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers.Mp4
{
    public partial class Mp4Reader : IContainerProbeInfoProvider
    {
        private readonly bool probeMovieTimeline;

        ValueTask<(ContainerInfo Info, IReadOnlyList<EncodedStreamInfo> Streams)> IContainerProbeInfoProvider.ReadProbeInfoAsync(
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<EncodedStreamInfo> result = Streams;
            if (probeMovieTimeline && TimestampMode == Mp4TimestampMode.Media)
            {
                EncodedStreamInfo[]? projected = null;
                foreach (Mp4TrackInfo track in Tracks)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    EncodedStreamInfo stream = track.Stream;
                    if (Mp4LinearTimeline.Resolve(stream.TimeBase, track.Edits, 0, out _) is Mp4LinearTimeline timeline &&
                        timeline.TimeBase != stream.TimeBase)
                    {
                        projected ??= Streams.ToArray();
                        projected[stream.StreamIndex] = ProjectStream(stream, timeline.TimeBase);
                    }
                }
                result = projected ?? Streams;
            }
            return ValueTask.FromResult((Info, result));
        }

        private static EncodedStreamInfo ProjectStream(EncodedStreamInfo original, TimeBase clock) =>
            clock == original.TimeBase ? original : new EncodedStreamInfo(original.StreamIndex, original.Kind,
                original.CodecId, original.Format, clock, original.Configuration.Span, original.DisplayMatrix,
                original.CodedDuration, original.ColorDescription, original.AspectRatioDescription)
            {
                CodecFourCc = original.CodecFourCc,
                PresentationOrigin = original.PresentationOrigin,
                DefaultFrameDuration = original.DefaultFrameDuration,
                VideoDimensions = original.VideoDimensions,
                VideoFormat = original.VideoFormat
            };

        private ContainerStreamInfo DescribeTrack(Mp4TrackInfo track)
        {
            MediaTimeRange? visible = null;
            string? restriction = null;
            if (track.Edits.Count > 0 &&
                Mp4LinearTimeline.Resolve(track.Stream.TimeBase, track.Edits, 0, out restriction) is not null)
            {
                MediaDuration length = track.Edits[^1].Duration;
                long start = track.Edits.Count == 2 ? track.Edits[0].Duration.Value : 0;
                if ((!fragmented || length.Value != 0) && length.Value <= long.MaxValue - start)
                {
                    visible = new(new(start, length.TimeBase), new(start + length.Value, length.TimeBase));
                }
            }
            return new ContainerStreamInfo(track.Stream.StreamIndex, track.PresentationDuration,
                track.MetadataScope.Tags, track.PacketIndex, track.Language.Language,
                dates: track.HeaderDates.GetTags("tkhd", "trak/tkhd").Concat(track.MediaDates.GetTags("mdhd", "trak/mdia/mdhd")),
                averageFrameRate: track.AverageFrameRate)
            {
                PresentationRange = visible,
                PresentationRestriction = restriction,
                DeclaredCodecProfile = track.SampleEntry switch
                {
                    "apco" => new("Proxy"),
                    "apcs" => new("LT"),
                    "apcn" => new("Standard"),
                    "apch" => new("HQ"),
                    "ap4h" => new("4444"),
                    "ap4x" => new("4444 XQ"),
                    _ => null
                }
            };
        }
    }
}
