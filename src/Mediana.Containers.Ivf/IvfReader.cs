// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Ivf
{
    internal class IvfReader(IByteSource source, MediaBufferAllocator allocator, IvfHeader header, byte[] scratch) : IContainerReader
    {
        private const int PacketHeaderSize = 12;
        private long position = IvfHeader.Size;
        private bool ended;
        private bool disposed;
        private bool faulted;
        private int busy;

        public IReadOnlyList<EncodedStreamInfo> Streams { get; } = Array.AsReadOnly(new[] { header.Stream });
        public ContainerInfo Info { get; } = new("ivf", metadata: new("ivf",
            [new("ivf", "width", (int)header.Width), new("ivf", "height", (int)header.Height),
                new("ivf", "length-field", header.LengthField)]));

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted)
                {
                    throw new InvalidOperationException("The IVF reader has failed.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (ended)
                {
                    return null;
                }
                bool succeeded = false;
                try
                {
                    MediaPacket? packet = await ReadCoreAsync(cancellationToken).ConfigureAwait(false);
                    ended = packet is null;
                    succeeded = true;
                    return packet;
                }
                finally
                {
                    faulted = !succeeded;
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<MediaPacket?> ReadCoreAsync(CancellationToken cancellationToken)
        {
            Memory<byte> bytes = scratch.AsMemory(0, PacketHeaderSize);
            int count = await source.ReadAsync(bytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (count == 0)
            {
                return null;
            }
            if ((uint)count > PacketHeaderSize)
            {
                throw new InvalidDataException("The IVF source returned an invalid read length.");
            }
            await source.ReadExactlyAsync(bytes[count..], cancellationToken).ConfigureAwait(false);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span);
            long timestamp = BinaryPrimitives.ReadInt64LittleEndian(bytes.Span[4..]);
            position = checked(position + PacketHeaderSize);
            if (size == 0 || source.Length is long length && size > length - position)
            {
                throw new InvalidDataException("The IVF frame is empty or extends beyond the source.");
            }
            if (size > int.MaxValue)
            {
                throw new NotSupportedException("The IVF frame exceeds the supported packet storage size.");
            }
            using WritableMediaBuffer writable = allocator.Allocate((int)size);
            await source.ReadExactlyAsync(writable.Memory, cancellationToken).ConfigureAwait(false);
            position = checked(position + size);
            using MediaBuffer payload = writable.Publish();
            return new(0, payload, new MediaTimestamp(timestamp, Streams[0].TimeBase));
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            disposed = true;
            Volatile.Write(ref busy, 0);
            return ValueTask.CompletedTask;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent IVF reader operations are not supported.");
            }
        }
    }
}
