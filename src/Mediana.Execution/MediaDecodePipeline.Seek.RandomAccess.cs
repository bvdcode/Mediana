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
        private async ValueTask SeekWithRandomAccessAsync(IndexedPacketReader indexed, MediaTimestamp target,
            bool forward, CancellationToken cancellationToken)
        {
            long before = indexed.Count;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ContainerSeekPoint? candidate = indexed.FindSeekPoint(target, before, cancellationToken);
                if (forward && candidate is null)
                {
                    return;
                }
                ContainerSeekPoint point = candidate
                    ?? throw new NotSupportedException("No independently decodable packet is available for the requested seek.");
                ValidateSeekCandidate(point, target, before);
                if (forward && point.PacketIndex <= indexed.NextPacketIndex)
                {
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
                    cancellationToken.ThrowIfCancellationRequested();
                    RestartAtSeekPoint(indexed, point, recovery.Value, packet);
                    return;
                }
                before = point.PacketIndex;
            }
        }

        private void ValidateSeekCandidate(ContainerSeekPoint point, MediaTimestamp target, long before)
        {
            if (point.StreamIndex != streamIndex || point.PacketIndex < 0 || point.PacketIndex >= before ||
                (point.PacketIndex != 0 && point.PresentationTime.CompareTo(target) > 0))
            {
                throw new InvalidDataException("The container returned an invalid seek candidate.");
            }
        }

        private void RestartAtSeekPoint(IndexedPacketReader indexed, ContainerSeekPoint point, RandomAccessRecovery recovery,
            MediaPacket packet)
        {
            if (recovery.RequiredPrerollPackets != 0)
            {
                throw new NotSupportedException("This codec restart requires decoder and container preroll support.");
            }
            decoder.Reset();
            SetRestartPosition(indexed, point, packet);
        }

        private void SetRestartPosition(IndexedPacketReader indexed, ContainerSeekPoint point, MediaPacket packet)
        {
            pendingPacket?.Dispose();
            pendingPacket = packet.Retain();
            indexed.Reposition(point.PacketIndex + 1);
            inputCompleted = false;
            ended = false;
        }
    }
}
