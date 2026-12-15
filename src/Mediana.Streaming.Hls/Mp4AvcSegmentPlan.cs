// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Mediana.Core;

namespace Mediana.Streaming.Hls
{
    /// <summary>An immutable video boundary plan from MP4 metadata, with optional AVC IDR inspection.
    /// Preserves reader cursors. Does not reconstruct pictures, mux segments or calculate audio coverage.</summary>
    public class Mp4AvcSegmentPlan
    {
        private Mp4AvcSegmentPlan(EncodedStreamInfo videoStream, Mp4AvcSegment[] segments)
        {
            VideoStream = videoStream;
            Segments = Array.AsReadOnly(segments);
        }

        public EncodedStreamInfo VideoStream { get; }
        public IReadOnlyList<Mp4AvcSegment> Segments { get; }

        public static ValueTask<Mp4AvcSegmentPlan> CreateAsync(Mp4Reader reader, int videoStreamIndex,
            HlsPlanningOptions? options = null, CancellationToken cancellationToken = default)
            => CreateCoreAsync(reader, videoStreamIndex, options, true, cancellationToken);

        /// <summary>Plans from container sync declarations without reading encoded payloads.
        /// Each requested segment must validate its opening random-access packet before publication.</summary>
        public static ValueTask<Mp4AvcSegmentPlan> CreateFromIndexAsync(Mp4Reader reader, int videoStreamIndex,
            HlsPlanningOptions? options = null, CancellationToken cancellationToken = default)
            => CreateCoreAsync(reader, videoStreamIndex, options, false, cancellationToken);

        private static async ValueTask<Mp4AvcSegmentPlan> CreateCoreAsync(Mp4Reader reader, int videoStreamIndex,
            HlsPlanningOptions? options, bool inspectPackets, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentOutOfRangeException.ThrowIfNegative(videoStreamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(videoStreamIndex, reader.Streams.Count);
            options ??= new();
            options.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.TimestampMode != Mp4TimestampMode.LinearMovie)
            {
                throw new ArgumentException("MP4 segment planning requires the linear movie timestamp mode.", nameof(reader));
            }
            EncodedStreamInfo stream = reader.Streams[videoStreamIndex];
            Mp4AvcSegment[] segments = await AvcSegmentPlanner.CreateAsync(reader, stream, options, inspectPackets,
                null, cancellationToken).ConfigureAwait(false);
            return new(stream, segments);
        }
    }
}
