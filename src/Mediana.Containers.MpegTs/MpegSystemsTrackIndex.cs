// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    internal class MpegSystemsTrackIndex(IReadOnlyList<MpegSystemsPacket> packets,
        IReadOnlyList<ContainerVideoPresentationUnit>? pictures = null, MediaTimeRange? presentation = null,
        bool framed = false)
    {
        public IReadOnlyList<MpegSystemsPacket> Packets { get; } = packets;
        public IReadOnlyList<ContainerVideoPresentationUnit>? Pictures { get; } = pictures;
        public MediaTimeRange? Presentation { get; } = presentation;
        public bool Framed { get; } = framed;
        private readonly int[]? restartPackets = pictures is null ? null : GetRestartPackets(packets);

        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, int before, CancellationToken token)
        {
            if (before == 0) { return null; }
            if (restartPackets is null)
            {
                for (int i = before - 1; i >= 0; i--)
                {
                    token.ThrowIfCancellationRequested();
                    if (TrySeekPoint(i, target, out MediaTimestamp time)) { return new(streamIndex, i, time); }
                }
                return null;
            }
            int located = Array.BinarySearch(restartPackets, before);
            int first = located < 0 ? ~located - 1 : located - 1;
            for (int i = first; i >= 0; i--)
            {
                token.ThrowIfCancellationRequested();
                int index = restartPackets[i];
                if (TrySeekPoint(index, target, out MediaTimestamp time)) { return new(streamIndex, index, time); }
            }
            return null;
        }

        private bool TrySeekPoint(int index, MediaTimestamp target, out MediaTimestamp time)
        {
            MpegSystemsPacket packet = Packets[index];
            time = packet.PresentationTime.GetValueOrDefault();
            return packet.PresentationTime.HasValue && (index == 0 ||
                packet.RandomAccess == true && time.CompareTo(target) <= 0);
        }

        private static int[] GetRestartPackets(IReadOnlyList<MpegSystemsPacket> packets)
        {
            List<int> restart = [0];
            for (int i = 1; i < packets.Count; i++)
            {
                if (packets[i].RandomAccess == true) { restart.Add(i); }
            }
            return restart.ToArray();
        }
    }
}
