// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;
using Mediana.Codecs;
using Mediana.Core;
using Mediana.Execution;

namespace Mediana
{
    internal class IndexedVideoEncodeSource(IndexedVideoDecodeGroup[] groups, IIndependentVideoEncoder declaration,
        IndexedVideoGroupEncoder encoder, MediaInputProgress progress) : IEncodedPacketSource
    {
        private readonly Channel<MediaPacket>[] packets = groups.Select(_ => MediaEncodeChannel.Create<MediaPacket>(64)).ToArray();
        private CancellationTokenSource? lifetime;
        private Task? workers;
        private int current;
        private bool disposed;

        public EncodedStreamInfo Stream => declaration.Stream;

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            bool success = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (lifetime is null)
                {
                    lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    CancellationToken token = lifetime.Token;
                    workers = Task.WhenAll(packets.Select((_, index) => Task.Run(() => PublishAsync(index, token), CancellationToken.None)));
                }
                while (current < packets.Length)
                {
                    MediaPacket? packet = await MediaEncodeChannel.ReadAsync(packets[current].Reader, cancellationToken).ConfigureAwait(false);
                    if (packet is not null)
                    {
                        try
                        {
                            declaration.ValidatePacket(packet);
                            progress.Add(packet.Duration);
                            success = true;
                            return packet;
                        }
                        finally
                        {
                            if (!success)
                            {
                                packet.Dispose();
                            }
                        }
                    }
                    current++;
                }
                success = true;
                return null;
            }
            finally
            {
                if (!success)
                {
                    await DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private async Task PublishAsync(int index, CancellationToken token)
        {
            ChannelWriter<MediaPacket> writer = packets[index].Writer;
            Exception? failure = await MediaEncodeChannel.ObserveAsync(encoder.WriteAsync(groups[index], writer, token), token).ConfigureAwait(false);
            writer.TryComplete(failure);
        }

        public async ValueTask DisposeAsync()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            using CancellationTokenSource? cancellation = lifetime;
            try
            {
                if (cancellation is not null)
                {
                    try { await cancellation.CancelAsync().ConfigureAwait(false); }
                    finally { await workers!.ConfigureAwait(false); }
                }
            }
            finally
            {
                MediaResourceCleanup.DisposeAll(Drain());
                GC.SuppressFinalize(this);
            }
        }

        private IEnumerable<MediaPacket> Drain()
        {
            foreach (Channel<MediaPacket> channel in packets)
            {
                while (channel.Reader.TryRead(out MediaPacket? packet))
                {
                    yield return packet;
                }
            }
        }
    }
}
