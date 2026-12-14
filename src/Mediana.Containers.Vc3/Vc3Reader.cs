// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Vc3
{
    internal class Vc3Reader : IContainerReader
    {
        private readonly IByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly byte[] prefix;
        private readonly TimeBase? clock;
        private long offset;
        private long picture;
        private int busy;
        private bool faulted;
        private bool disposed;
        private bool ended;

        internal Vc3Reader(IByteSource source, MediaBufferAllocator allocator, Vc3CodingUnitHeader first,
            byte[] prefix, FrameRate? frameRate)
        {
            this.source = source;
            this.allocator = allocator;
            this.prefix = prefix;
            TimeBase streamClock = new(1, 1);
            if (frameRate is FrameRate rate)
            {
                streamClock = new(checked((int)rate.Denominator), checked((int)rate.Numerator));
                clock = streamClock;
            }
            Streams = Array.AsReadOnly(new[]
            {
                new EncodedStreamInfo(0, MediaKind.Video, Vc3CodingUnitHeader.CodecId, StreamFormats.Vc3, streamClock,
                    displayMatrix: VideoDisplayMatrix.Identity)
            });
            Info = new("vc3", streamInfo: [new(0, null, null, null, null, null, null, frameRate)
            {
                DeclaredCodecProfile = new(first.Profile.Name),
            }]);
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted)
                {
                    throw new InvalidOperationException("The VC-3 elementary reader has failed.");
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

        public ValueTask DisposeAsync()
        {
            Enter();
            disposed = true;
            Volatile.Write(ref busy, 0);
            return ValueTask.CompletedTask;
        }

        internal static int GetPacketSize(Vc3CodingUnitHeader header)
        {
            int bytes = header.FixedUnitBytes ??
                throw new NotSupportedException("An elementary VC-3 coding unit requires an explicit or profile-defined size.");
            if (header.Profile.SeparateFields && bytes > int.MaxValue / 2)
            {
                throw new NotSupportedException("The VC-3 picture exceeds the supported packet size.");
            }
            return header.Profile.SeparateFields ? 2 * bytes : bytes;
        }

        private async ValueTask<MediaPacket?> ReadCoreAsync(CancellationToken token)
        {
            if (offset != 0)
            {
                int count = await source.ReadAsync(prefix, token).ConfigureAwait(false);
                if (count == 0)
                {
                    token.ThrowIfCancellationRequested();
                    return null;
                }
                if ((uint)count > prefix.Length)
                {
                    throw new InvalidDataException("The VC-3 source returned an invalid read length.");
                }
                await source.ReadExactlyAsync(prefix.AsMemory(count), token).ConfigureAwait(false);
            }
            int bytes = GetPacketSize(Vc3CodingUnitHeader.Read(prefix));
            if (source.Length is long length && bytes > length - offset)
            {
                throw new InvalidDataException("The final VC-3 picture is truncated.");
            }
            using WritableMediaBuffer writer = allocator.Allocate(bytes);
            prefix.AsSpan().CopyTo(writer.Span);
            await source.ReadExactlyAsync(writer.Memory[prefix.Length..], token).ConfigureAwait(false);
            using MediaBuffer packet = writer.Publish();
            MediaTimestamp? start = clock is TimeBase timeBase ? new(picture, timeBase) : null;
            MediaDuration? duration = clock is TimeBase frameClock ? new(1, frameClock) : null;
            offset = checked(offset + bytes);
            picture = checked(picture + 1);
            return new(0, packet, start, start, duration, isKeyFrame: true);
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent VC-3 reader operations are not supported.");
            }
        }
    }
}
