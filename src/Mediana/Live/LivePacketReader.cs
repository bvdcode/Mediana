// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;
using Mediana.Containers;
using Mediana.Core;

namespace Mediana
{
    /// <summary>One packet waiting for the track decoder, in addition to input in flight.</summary>
    internal class LivePacketReader : IContainerReader, IDisposable
    {
        private readonly Channel<(MediaPacket Packet, long Received)> channel;
        private readonly LiveVideoRecovery? recovery;
        private readonly TimeProvider clock;
        private readonly TimeSpan? maxLag;
        private bool awaitingStart;
        private long received;
        private long skipped;
        private long restarts;

        public LivePacketReader(ContainerInfo info, EncodedStreamInfo stream, bool independent,
            LiveVideoRecovery? recovery, LivePlaybackOptions options)
        {
            Info = info;
            Streams = [stream];
            this.recovery = recovery;
            clock = options.TimeProvider;
            maxLag = options.MaxVideoLag;
            awaitingStart = recovery?.AwaitStart == true;
            channel = Channel.CreateBounded<(MediaPacket Packet, long Received)>(new BoundedChannelOptions(1)
            {
                SingleReader = true,
                SingleWriter = true,
                FullMode = independent ? BoundedChannelFullMode.DropOldest : BoundedChannelFullMode.Wait
            }, entry => Skip(entry.Packet));
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }
        public long Received => Interlocked.Read(ref received);
        public long Skipped => Interlocked.Read(ref skipped);
        public long Restarts => Interlocked.Read(ref restarts);

        // Ownership passes to the channel only after a successful write.
        public ValueTask WriteAsync(MediaPacket packet, CancellationToken token)
        {
            Interlocked.Increment(ref received);
            long arrival = recovery is null || maxLag is null ? 0 : clock.GetTimestamp();
            return channel.Writer.WriteAsync((packet, arrival), token);
        }

        public void Complete() => channel.Writer.TryComplete();

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            bool restarting = false;
            while (await channel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!channel.Reader.TryRead(out (MediaPacket Packet, long Received) entry)) { continue; }
                MediaPacket packet = entry.Packet;
                bool transferred = false;
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (recovery is not null && (awaitingStart || restarting ||
                        maxLag is TimeSpan delay && clock.GetElapsedTime(entry.Received) >= delay))
                    {
                        if (!awaitingStart && !restarting)
                        {
                            recovery.Reset();
                            restarting = true;
                        }
                        if (!recovery.Prepare(packet, cancellationToken))
                        {
                            Interlocked.Increment(ref skipped);
                            continue;
                        }
                        awaitingStart = false;
                        if (restarting) { Interlocked.Increment(ref restarts); }
                    }
                    transferred = true;
                    return packet;
                }
                finally
                {
                    if (!transferred) { packet.Dispose(); }
                }
            }
            return null;
        }

        private void Skip(MediaPacket packet)
        {
            Interlocked.Increment(ref skipped);
            packet.Dispose();
        }

        public void Dispose()
        {
            Complete();
            if (channel.Reader.TryRead(out (MediaPacket Packet, long Received) entry)) { entry.Packet.Dispose(); }
            GC.SuppressFinalize(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
