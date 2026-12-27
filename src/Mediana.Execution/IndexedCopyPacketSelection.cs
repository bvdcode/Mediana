// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    internal readonly record struct IndexedCopyPacketSelection(long FirstPacket, long LastPacket,
        MediaTimestamp EarliestPresentation, MediaTimestamp LatestPresentation, long FinalPresentationPacket)
    {
        internal static IndexedCopyPacketSelection? Find(IIndexedPacketTimingReader reader, int streamIndex,
            long count, MediaTimeRange selection, CancellationToken cancellationToken)
        {
            long first = -1;
            long last = -1;
            MediaTimestamp? earliest = null;
            MediaTimestamp? latest = null;
            long finalPresentationPacket = -1;
            bool closed = false;
            for (long index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ContainerPacketTiming timing = reader.GetPacketTiming(streamIndex, index, cancellationToken);
                MediaTimestamp presentation = timing.PresentationTime
                    ?? throw new NotSupportedException("Interval copy requires known presentation times.");
                bool selected = presentation.CompareTo(selection.Start) >= 0 && presentation.CompareTo(selection.End) < 0;
                if (!selected)
                {
                    closed |= first >= 0;
                    continue;
                }
                if (closed)
                {
                    throw new NotSupportedException("The selected presentation interval is not contiguous in decode order.");
                }
                if (first < 0) { first = index; }
                last = index;
                if (earliest is null || presentation.CompareTo(earliest.Value) < 0) { earliest = presentation; }
                if (latest is null || presentation.CompareTo(latest.Value) > 0)
                {
                    latest = presentation;
                    finalPresentationPacket = index;
                }
            }
            return first < 0
                ? null
                : new(first, last, earliest!.Value, latest!.Value, finalPresentationPacket);
        }
    }
}
