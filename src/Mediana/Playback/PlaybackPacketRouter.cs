// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Execution;

namespace Mediana
{
    /// <summary>Playback advances one track at a time. Retain interleaved packets for the
    /// other selected tracks and charge each physical read, including EOF, exactly once.</summary>
    internal class PlaybackPacketRouter(IContainerReader source, MediaReadBudget budget) : IDisposable
    {
        private readonly Dictionary<int, Queue<MediaPacket>> pending = [];
        private bool ended;

        public IContainerReader Register(EncodedStreamInfo stream)
        {
            pending.Add(stream.StreamIndex, []);
            return new PlaybackPacketCursor(this, source.Info, stream);
        }

        public async ValueTask<MediaPacket?> ReadAsync(int index, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (pending[index].TryDequeue(out MediaPacket? next)) { return next; }
            while (!ended)
            {
                token.ThrowIfCancellationRequested();
                budget.CountPacketRead();
                MediaPacket? packet = await source.ReadPacketAsync(token).ConfigureAwait(false);
                if (packet is null)
                {
                    ended = true;
                    break;
                }
                if (packet.StreamIndex == index) { return packet; }
                if (pending.TryGetValue(packet.StreamIndex, out Queue<MediaPacket>? queue))
                {
                    queue.Enqueue(packet);
                }
                else
                {
                    packet.Dispose();
                }
            }
            return null;
        }

        public void Dispose()
        {
            MediaResourceCleanup.DisposeAll(pending.Values.SelectMany(queue => queue));
            pending.Clear();
            GC.SuppressFinalize(this);
        }
    }
}
