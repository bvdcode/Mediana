// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    /// <summary>Selects exact packet-aligned presentation intervals with contiguous decode-order payload.
    /// Video starts and non-EOF ends require codec-validated independent access packets.
    /// Misaligned requests are rejected rather than enlarged or decoded implicitly.</summary>
    public static class IndexedCopyPlanner
    {
        public static async ValueTask<IndexedPacketRange> CreateAsync(IIndexedPacketTimingReader reader, int streamIndex,
            MediaTimeRange selection, IRandomAccessInspector? inspector = null, MediaReadBudget? budget = null,
            CancellationToken cancellationToken = default)
            => await CreateAsync(reader, streamIndex, selection, PacketCopyAlignment.Exact, inspector, budget, cancellationToken).ConfigureAwait(false);

        /// <summary>PresentationStarts assigns every packet to the half-open interval containing its presentation start.
        /// Audio packets may cross the selected end. Video still requires independent decode boundaries.</summary>
        public static ValueTask<IndexedPacketRange> CreateAsync(IIndexedPacketTimingReader reader, int streamIndex,
            MediaTimeRange selection, PacketCopyAlignment alignment, IRandomAccessInspector? inspector = null,
            MediaReadBudget? budget = null, CancellationToken cancellationToken = default) =>
            CreateAsync(reader, streamIndex, selection, alignment, inspector, budget, null, cancellationToken);

        internal static async ValueTask<IndexedPacketRange> CreateAsync(IIndexedPacketTimingReader reader, int streamIndex,
            MediaTimeRange selection, PacketCopyAlignment alignment, IRandomAccessInspector? inspector,
            MediaReadBudget? budget, MediaBufferAllocator? allocator, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(reader);
            if (!Enum.IsDefined(alignment)) { throw new ArgumentOutOfRangeException(nameof(alignment)); }
            selection.Start.TimeBase.Validate();
            selection.End.TimeBase.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            EncodedStreamInfo stream = reader.Streams.SingleOrDefault(item => item.StreamIndex == streamIndex)
                ?? throw new ArgumentOutOfRangeException(nameof(streamIndex));
            bool completePacket = stream.Format.Boundary switch
            {
                EncodedPacketBoundary.AccessUnit => true,
                EncodedPacketBoundary.TransportFrame => stream.Kind == MediaKind.Audio,
                EncodedPacketBoundary.ArbitraryBytes or EncodedPacketBoundary.SampleBlock => false,
                _ => throw new ArgumentOutOfRangeException(nameof(reader), "The stream packet boundary is invalid.")
            };
            if (!completePacket || stream.Kind is not (MediaKind.Audio or MediaKind.Video))
            { throw new NotSupportedException("Interval copy requires complete timed audio or video packets."); }
            long count = reader.GetPacketCount(streamIndex);
            IndexedCopyPacketSelection? packets = IndexedCopyPacketSelection.Find(reader, streamIndex, count, selection, cancellationToken);
            switch (alignment)
            {
                case PacketCopyAlignment.Exact:
                    if (packets is null || packets.Value.EarliestPresentation != selection.Start)
                    { throw new NotSupportedException("Compressed copy requires a nonempty interval starting on a packet boundary."); }
                    ValidateExactEnd(reader, streamIndex, stream, packets.Value, selection, cancellationToken);
                    break;
                case PacketCopyAlignment.PresentationStarts:
                    if (packets is null) { return new(count, 0); }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(alignment));
            }
            if (stream.Kind == MediaKind.Video)
            {
                ArgumentNullException.ThrowIfNull(inspector);
                await IndexedCopyBoundaryVerifier.VerifyAsync(reader, streamIndex, count, packets!.Value, inspector,
                    budget, allocator, cancellationToken).ConfigureAwait(false);
            }
            return new(packets.Value.FirstPacket, checked(packets.Value.LastPacket - packets.Value.FirstPacket + 1));
        }

        private static void ValidateExactEnd(IIndexedPacketTimingReader reader, int streamIndex, EncodedStreamInfo stream,
            IndexedCopyPacketSelection packets, MediaTimeRange selection, CancellationToken cancellationToken)
        {
            MediaTimestamp latest = packets.LatestPresentation;
            MediaDuration? finalDuration;
            if (stream.Kind == MediaKind.Video && reader is IIndexedVideoPresentationReader videoPresentation)
            {
                (MediaTimestamp start, MediaTimestamp lastTime, MediaDuration? extent) = FindPresentationExtent(
                    videoPresentation, streamIndex, packets.FirstPacket, packets.LastPacket, selection, cancellationToken);
                if (start != selection.Start)
                { throw new NotSupportedException("Compressed copy requires an exact first displayed-picture boundary."); }
                latest = lastTime;
                finalDuration = extent;
            }
            else
            {
                ContainerPacketTiming final = reader.GetPacketTiming(streamIndex, packets.FinalPresentationPacket, cancellationToken);
                finalDuration = reader is IIndexedPresentationTimingReader presentation
                    ? presentation.GetPresentationDuration(streamIndex, packets.FinalPresentationPacket, cancellationToken) : final.Duration;
            }
            MediaDuration duration = finalDuration ?? throw new NotSupportedException("Compressed copy requires a known final presentation duration.");
            TimeBase clock = TimeBase.Common(latest.ReduceClock().TimeBase,
                new MediaTimestamp(duration.Value, duration.TimeBase).ReduceClock().TimeBase);
            MediaTimestamp end = new(checked(latest.Rescale(clock, TimestampRounding.TowardZero).Value +
                new MediaTimestamp(duration.Value, duration.TimeBase).Rescale(clock, TimestampRounding.TowardZero).Value), clock);
            if (end != selection.End) { throw new NotSupportedException("Compressed copy requires an exact final packet boundary."); }
        }

        private static (MediaTimestamp Start, MediaTimestamp Last, MediaDuration? Duration) FindPresentationExtent(
            IIndexedVideoPresentationReader reader, int stream, long firstPacket, long lastPacket,
            MediaTimeRange selection, CancellationToken token)
        {
            MediaTimestamp? first = null;
            ContainerVideoPresentationUnit? last = null;
            long count = reader.GetPresentationUnitCount(stream);
            for (long index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                ContainerVideoPresentationUnit unit = reader.GetPresentationUnit(stream, index, token);
                if (unit.PacketIndex < firstPacket || unit.PacketIndex > lastPacket) { continue; }
                MediaTimestamp pts = unit.PresentationTime ?? throw new NotSupportedException("Exact video copy requires known displayed-picture timestamps.");
                if (pts.CompareTo(selection.Start) < 0 || pts.CompareTo(selection.End) >= 0)
                { throw new NotSupportedException("Exact video copy cannot split the displayed pictures of one coded packet."); }
                if (first is null || pts.CompareTo(first.Value) < 0) { first = pts; }
                if (last is null || pts.CompareTo(last.Value.PresentationTime!.Value) > 0) { last = unit; }
            }
            if (first is null || last is null)
            { throw new NotSupportedException("Exact video copy requires at least one displayed picture."); }
            return (first.Value, last.Value.PresentationTime!.Value, last.Value.Duration);
        }
    }
}
