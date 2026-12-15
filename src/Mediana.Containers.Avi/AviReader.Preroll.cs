// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Containers.Avi
{
    public partial class AviReader : IIndexedPrerollReader
    {
        public ContainerSeekPoint? FindPrerollOutput(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken = default)
        {
            EnsureReadable();
            AviTrack track = Track(streamIndex);
            if (track.Stream.Kind != MediaKind.Audio)
            {
                return FindSeekPoint(streamIndex, target, beforePacketIndex, cancellationToken);
            }
            target.TimeBase.Validate();
            ArgumentOutOfRangeException.ThrowIfNegative(beforePacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(beforePacketIndex, track.Packets.Count);
            cancellationToken.ThrowIfCancellationRequested();
            if (beforePacketIndex == 0)
            {
                return null;
            }
            long index = Math.Max(0, FindDecodeOrderUpperBound(track, target, beforePacketIndex, cancellationToken) - 1);
            return new(streamIndex, index, PresentationTime(track, track.Packets[index]));
        }

        public ContainerSeekPoint GetPrerollStart(int streamIndex, long outputPacketIndex, int minimumPrecedingPackets,
            CancellationToken cancellationToken = default)
        {
            EnsureReadable();
            AviTrack track = Track(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(outputPacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(outputPacketIndex, track.Packets.Count);
            ArgumentOutOfRangeException.ThrowIfNegative(minimumPrecedingPackets);
            cancellationToken.ThrowIfCancellationRequested();
            long start = Math.Max(0, outputPacketIndex - minimumPrecedingPackets);
            MediaTimestamp time = PresentationTime(track, track.Packets[start]);
            if (track.Stream.Kind == MediaKind.Audio)
            {
                return new(streamIndex, start, time);
            }
            return FindSeekPoint(streamIndex, time, start + 1, cancellationToken)
                ?? throw new NotSupportedException("No AVI sync packet is available before the preroll position.");
        }
    }
}
