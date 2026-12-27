// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    internal static class IndexedCopyBoundaryVerifier
    {
        internal static async ValueTask VerifyAsync(IIndexedPacketTimingReader reader, int streamIndex, long count,
            IndexedCopyPacketSelection packets, IRandomAccessInspector inspector, MediaReadBudget? budget,
            MediaBufferAllocator? allocator, CancellationToken cancellationToken)
        {
            if (inspector is IRandomAccessOriginInspector origin && origin.RequiresOriginPacket)
            {
                budget?.CountPacketRead();
                using MediaPacket packet = await reader.ReadPacketAtAsync(streamIndex, 0, cancellationToken).ConfigureAwait(false);
                if (packet.StreamIndex != streamIndex)
                {
                    throw new InvalidDataException("The opening packet differs from its indexed stream.");
                }
                origin.InspectOrigin(packet, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
            }
            await VerifyRestartAsync(packets.FirstPacket, packets.EarliestPresentation).ConfigureAwait(false);
            if (packets.LastPacket + 1 < count)
            {
                MediaTimestamp boundary = reader.GetPacketTiming(streamIndex, packets.LastPacket + 1, cancellationToken).PresentationTime
                    ?? throw new NotSupportedException("Video copy requires known next access-point timing.");
                await VerifyRestartAsync(packets.LastPacket + 1, boundary).ConfigureAwait(false);
            }

            async ValueTask VerifyRestartAsync(long index, MediaTimestamp expected)
            {
                budget?.CountPacketRead();
                if (allocator is not null && reader is IIndexedPacketRangeReader && inspector is IRangedRandomAccessInspector)
                {
                    RandomAccessInspection access = await IndexedRandomAccessInspection.InspectAsync(reader, streamIndex,
                        index, inspector, allocator, cancellationToken).ConfigureAwait(false);
                    if (access == RandomAccessInspection.Independent)
                    {
                        if (reader.GetPacketTiming(streamIndex, index, cancellationToken).PresentationTime != expected)
                        {
                            throw new NotSupportedException("Video copy boundaries require codec-validated independent access packets.");
                        }
                        return;
                    }
                    if (access == RandomAccessInspection.NotIndependent)
                    {
                        throw new NotSupportedException("Video copy boundaries require codec-validated independent access packets.");
                    }
                }
                using MediaPacket packet = await reader.ReadPacketAtAsync(streamIndex, index, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (packet.StreamIndex != streamIndex || packet.PresentationTime != expected || !inspector.IsRandomAccess(packet, cancellationToken))
                {
                    throw new NotSupportedException("Video copy boundaries require codec-validated independent access packets.");
                }
            }
        }
    }
}
