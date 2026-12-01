// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;
using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Execution
{
    internal class IndependentVideoEncodeSource(
        Func<CancellationToken, ValueTask<VideoFrame?>> read,
        Func<IIndependentVideoEncoder> create,
        IIndependentVideoEncoder declaration,
        int frameCapacity) : IEncodedPacketSource
    {
        private const int MaximumConcurrentGroups = 2;
        private readonly Channel<IndependentVideoEncodeGroup> ordered = MediaEncodeChannel.Create<IndependentVideoEncodeGroup>(MaximumConcurrentGroups);
        private readonly SemaphoreSlim groupSlots = new(MaximumConcurrentGroups, MaximumConcurrentGroups);
        private readonly SemaphoreSlim frameSlots = new(frameCapacity, frameCapacity);
        private readonly HashSet<IndependentVideoEncodeGroup> groups = [];
        private CancellationTokenSource? lifetime;
        private Task? producer;
        private IndependentVideoEncodeGroup? consuming;
        private bool disposed;

        public EncodedStreamInfo Stream => declaration.Stream;

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            bool succeeded = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (producer is null)
                {
                    lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    CancellationToken token = lifetime.Token;
                    producer = Task.Run(() => ProduceAsync(token));
                }
                MediaPacket? packet = await ReadOrderedPacketAsync(cancellationToken).ConfigureAwait(false);
                succeeded = true;
                return packet;
            }
            finally
            {
                if (!succeeded)
                {
                    await DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        private async ValueTask<MediaPacket?> ReadOrderedPacketAsync(CancellationToken token)
        {
            while (true)
            {
                consuming ??= await MediaEncodeChannel.ReadAsync(ordered.Reader, token).ConfigureAwait(false);
                if (consuming is not IndependentVideoEncodeGroup group)
                {
                    return null;
                }
                MediaPacket? packet = await MediaEncodeChannel.ReadAsync(group.Output, token).ConfigureAwait(false);
                if (packet is not null)
                {
                    bool validated = false;
                    try
                    {
                        declaration.ValidatePacket(packet);
                        validated = true;
                        return packet;
                    }
                    finally
                    {
                        if (!validated)
                        {
                            packet.Dispose();
                        }
                    }
                }
                await group.Worker.ConfigureAwait(false);
                lock (groups)
                {
                    groups.Remove(group);
                }
                consuming = null;
                groupSlots.Release();
            }
        }

        private async Task ProduceAsync(CancellationToken token)
        {
            IndependentVideoEncodeGroup? group = null;
            Exception? error = await MediaEncodeChannel.ObserveAsync(FillAsync(), token).ConfigureAwait(false);
            group?.Input.TryComplete(error);
            ordered.Writer.TryComplete(error);

            async Task FillAsync()
            {
                MediaTimestamp? groupStart = null;
                long groupIndex = 0;
                while (await ReadFrameAsync(token).ConfigureAwait(false) is VideoFrame frame)
                {
                    bool written = false;
                    try
                    {
                        MediaTimestamp timestamp = (frame.Timestamp ?? throw new InvalidDataException("Group encoding requires a video timestamp."))
                            .Rescale(Stream.TimeBase, TimestampRounding.TowardZero);
                        if (groupStart is not MediaTimestamp start || declaration.StartsGroup(timestamp, start))
                        {
                            group?.Input.TryComplete();
                            group = await StartGroupAsync(groupIndex++, token).ConfigureAwait(false);
                            groupStart = timestamp;
                        }
                        await group!.Input.WriteAsync(frame, token).ConfigureAwait(false);
                        written = true;
                    }
                    finally
                    {
                        if (!written)
                        {
                            try { frame.Dispose(); }
                            finally { ReleaseFrames(1); }
                        }
                    }
                }
            }
        }

        private async ValueTask<IndependentVideoEncodeGroup> StartGroupAsync(long index, CancellationToken token)
        {
            await groupSlots.WaitAsync(token).ConfigureAwait(false);
            IndependentVideoEncodeGroup group = new(index, frameCapacity, ReleaseFrames);
            lock (groups)
            {
                groups.Add(group);
            }
            group.Start(create, token);
            await ordered.Writer.WriteAsync(group, token).ConfigureAwait(false);
            return group;
        }

        private async ValueTask<VideoFrame?> ReadFrameAsync(CancellationToken token)
        {
            await frameSlots.WaitAsync(token).ConfigureAwait(false);
            VideoFrame? frame = null;
            try
            {
                frame = await read(token).ConfigureAwait(false);
                return frame;
            }
            finally
            {
                if (frame is null)
                {
                    ReleaseFrames(1);
                }
            }
        }

        private void ReleaseFrames(int count) => frameSlots.Release(count);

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
                    finally { await JoinAsync().ConfigureAwait(false); }
                }
            }
            finally
            {
                frameSlots.Dispose();
                groupSlots.Dispose();
                GC.SuppressFinalize(this);
            }
        }

        private async Task JoinAsync()
        {
            await producer!.ConfigureAwait(false);
            try
            {
                await Task.WhenAll(groups.Select(group => group.Worker)).ConfigureAwait(false);
            }
            finally
            {
                MediaResourceCleanup.DisposeAll(groups);
                groups.Clear();
            }
        }
    }
}
