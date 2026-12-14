// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;
using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core;

namespace Mediana
{
    /// <summary>One packet waiting for the track decoder, in addition to input in flight.</summary>
    internal class LivePacketReader : IContainerReader, IDisposable
    {
        private readonly Channel<(MediaPacket Packet, long Received)> channel;
        private readonly IRandomAccessInspector? inspector;
        private readonly Action reset;
        private readonly TimeProvider clock;
        private readonly TimeSpan maxLag;
        private long received;
        private long skipped;
        private long restarts;

        public LivePacketReader(ContainerInfo info, EncodedStreamInfo stream, bool independent,
            IRandomAccessInspector? inspector, Action reset, LivePlaybackOptions options)
        {
            Info = info;
            Streams = [stream];
            this.inspector = inspector;
            this.reset = reset;
            clock = options.TimeProvider;
            maxLag = options.MaxVideoLag.GetValueOrDefault();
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
            long arrival = inspector is null ? 0 : clock.GetTimestamp();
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
                    if (inspector is not null && (restarting || clock.GetElapsedTime(entry.Received) >= maxLag))
                    {
                        if (!restarting)
                        {
                            reset();
                            restarting = true;
                        }
                        if (!inspector.IsRandomAccess(packet, cancellationToken))
                        {
                            Interlocked.Increment(ref skipped);
                            continue;
                        }
                        Interlocked.Increment(ref restarts);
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
