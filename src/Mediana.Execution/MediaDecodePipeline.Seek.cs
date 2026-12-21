// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    public partial class MediaDecodePipeline<TFrame>
    {
        public bool CanSeek => reader is IndexedPacketReader indexed &&
            (randomAccessInspector is not null || (indexed.SupportsPreroll && decoder is IPacketPrerollDecoder));

        internal bool HasPendingRestart => pendingPacket is not null;

        internal MediaTimestamp? FindIndexedFrameTime(MediaTimestamp start, CancellationToken token)
        {
            if (decoder is not IIndexedVideoOpeningDecoder { HasOneFramePerPacket: true } ||
                reader is not IndexedPacketReader indexed)
            {
                return null;
            }
            MediaTimestamp? time = indexed.FindPacketTimeAtOrAfter(start, token);
            if (time is MediaTimestamp found && found.CompareTo(start) < 0)
            {
                throw new InvalidDataException("The indexed frame time precedes the requested presentation time.");
            }
            return time;
        }

        /// <summary>Restarts at a container candidate at or before target using codec inspection or required preroll,
        /// or at the first packet when target precedes its PTS. Preroll output is suppressed by the decoder;
        /// other frames before target remain available. Read budgets remain cumulative across seeks.</summary>
        public ValueTask SeekAsync(MediaTimestamp target, CancellationToken cancellationToken = default) =>
            SeekCoreAsync(target, false, cancellationToken);

        /// <summary>For a retained video position before the target, restart only if a later access point
        /// can skip packets. The presentation reader consumes any remaining preroll.</summary>
        internal ValueTask AdvanceVideoAsync(MediaTimestamp target, CancellationToken cancellationToken) =>
            SeekCoreAsync(target, true, cancellationToken);

        private async ValueTask SeekCoreAsync(MediaTimestamp target, bool forward, CancellationToken cancellationToken)
        {
            target.TimeBase.Validate();
            Enter();
            bool succeeded = false;
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted)
                {
                    throw new InvalidOperationException("The decoding pipeline has failed and must be disposed.");
                }
                if (reader is not IndexedPacketReader indexed)
                {
                    throw new NotSupportedException("Seeking requires indexed container packets.");
                }
                await InspectOriginAsync(indexed, cancellationToken).ConfigureAwait(false);
                if (decoder is IPacketPrerollDecoder preroll && indexed.SupportsPreroll)
                {
                    await SeekWithPrerollAsync(indexed, preroll, target, cancellationToken).ConfigureAwait(false);
                    succeeded = true;
                    return;
                }
                if (randomAccessInspector is null)
                {
                    throw new NotSupportedException("Seeking requires codec restart inspection or codec and container preroll support.");
                }
                long before = indexed.Count;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ContainerSeekPoint? candidate = indexed.FindSeekPoint(target, before, cancellationToken);
                    if (forward && candidate is null)
                    {
                        succeeded = true;
                        return;
                    }
                    ContainerSeekPoint point = candidate
                        ?? throw new NotSupportedException("No independently decodable packet is available for the requested seek.");
                    if (point.StreamIndex != streamIndex || point.PacketIndex < 0 || point.PacketIndex >= before ||
                        (point.PacketIndex != 0 && point.PresentationTime.CompareTo(target) > 0))
                    {
                        throw new InvalidDataException("The container returned an invalid seek candidate.");
                    }
                    // The decoder may have consumed later packets while reordering pictures.
                    if (forward && point.PacketIndex <= indexed.NextPacketIndex)
                    {
                        succeeded = true;
                        return;
                    }
                    CountPacketRead();
                    using MediaPacket packet = await indexed.ReadPacketAtAsync(point.PacketIndex, cancellationToken).ConfigureAwait(false);
                    if (packet.StreamIndex != streamIndex || packet.PresentationTime != point.PresentationTime)
                    {
                        throw new InvalidDataException("The seek packet differs from its container index.");
                    }
                    RandomAccessRecovery? recovery = InspectRestart(packet, cancellationToken, point.PacketIndex == 0);
                    if (recovery.HasValue)
                    {
                        if (recovery.Value.RequiredPrerollPackets != 0)
                        {
                            throw new NotSupportedException("This codec restart requires decoder and container preroll support.");
                        }
                        cancellationToken.ThrowIfCancellationRequested();
                        decoder.Reset();
                        pendingPacket?.Dispose();
                        pendingPacket = null;
                        pendingPacket = packet.Retain();
                        indexed.Reposition(point.PacketIndex + 1);
                        inputCompleted = false;
                        ended = false;
                        succeeded = true;
                        return;
                    }
                    before = point.PacketIndex;
                }
            }
            finally
            {
                try
                {
                    if (!succeeded)
                    {
                        faulted = true;
                        DisposeDecoder();
                    }
                }
                finally
                {
                    Volatile.Write(ref busy, 0);
                }
            }
        }

        private RandomAccessRecovery? InspectRestart(MediaPacket packet, CancellationToken cancellationToken, bool atOrigin)
        {
            if (atOrigin && randomAccessInspector is IRandomAccessOriginInspector origin)
            {
                if (!originInspected)
                {
                    InspectOrigin(origin, packet, cancellationToken);
                }
                if (originRecovery.HasValue)
                {
                    return originRecovery;
                }
            }
            if (randomAccessInspector is IRandomAccessRecoveryInspector recovery)
            {
                return recovery.InspectRecovery(packet, cancellationToken);
            }
            return randomAccessInspector is null || randomAccessInspector.IsRandomAccess(packet, cancellationToken)
                ? new RandomAccessRecovery(0) : null;
        }

        private async ValueTask InspectOriginAsync(IndexedPacketReader indexed, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (originInspected || randomAccessInspector is not IRandomAccessOriginInspector origin || !origin.RequiresOriginPacket)
            {
                return;
            }
            if (indexed.Count == 0)
            {
                throw new NotSupportedException("The empty stream has no opening packet for restart inspection.");
            }
            CountPacketRead();
            using MediaPacket packet = await indexed.ReadPacketAtAsync(0, cancellationToken).ConfigureAwait(false);
            if (packet.StreamIndex != streamIndex)
            {
                throw new InvalidDataException("The opening packet differs from its indexed stream.");
            }
            InspectOrigin(origin, packet, cancellationToken);
        }

        private void InspectOrigin(IRandomAccessOriginInspector origin, MediaPacket packet, CancellationToken cancellationToken)
        {
            RandomAccessRecovery? recovery = origin.InspectOrigin(packet, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            originRecovery = recovery;
            originInspected = true;
        }
    }
}
