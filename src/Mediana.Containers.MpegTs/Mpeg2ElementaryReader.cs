// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class Mpeg2ElementaryReader : IContainerReader, IContainerStreamMetadataProvider
    {
        private const int FragmentSize = 16 * 1024;
        private readonly IByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly VideoStreamMetadata metadata;
        private MediaBuffer? opening;
        private bool ended;
        private bool faulted;
        private bool disposed;
        private int busy;

        public Mpeg2ElementaryReader(IByteSource source, MediaBufferAllocator allocator,
            MpegVideoSequence sequence, MediaBuffer opening)
        {
            this.source = source;
            this.allocator = allocator;
            metadata = sequence.Metadata;
            TimeBase clock = new(checked((int)sequence.Rate.Denominator), checked((int)sequence.Rate.Numerator));
            Streams = Array.AsReadOnly(new[]
            {
                new EncodedStreamInfo(0, MediaKind.Video, "mpeg2video", StreamFormats.Mpeg2Video, clock,
                    displayMatrix: VideoDisplayMatrix.Identity) { PresentationOrigin = new(0, clock) }
            });
            Info = new("mpeg2video", streamInfo: [new(0, null, null, null, null, null, null, sequence.Rate)]);
            this.opening = opening.Retain();
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public StreamMetadata? GetStreamMetadata(int streamIndex)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNotEqual(streamIndex, 0);
            return metadata;
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted) { throw new InvalidOperationException("The MPEG-2 elementary reader has failed."); }
                cancellationToken.ThrowIfCancellationRequested();
                if (opening is MediaBuffer header)
                {
                    MediaPacket result = new(0, header);
                    opening = null;
                    header.Dispose();
                    succeeded = true;
                    return result;
                }
                if (ended) { succeeded = true; return null; }
                using WritableMediaBuffer writable = allocator.Allocate(FragmentSize);
                int count = await source.ReadAsync(writable.Memory, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)count > FragmentSize)
                {
                    throw new InvalidDataException("The source returned an invalid read length.");
                }
                if (count == 0) { ended = true; succeeded = true; return null; }
                using MediaBuffer retained = writable.Publish();
                using MediaBuffer payload = retained.Slice(0, count);
                MediaPacket packet = new(0, payload);
                succeeded = true;
                return packet;
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                    ReleaseHeader();
                }
                Volatile.Write(ref busy, 0);
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                ReleaseHeader();
            }
            finally { Volatile.Write(ref busy, 0); }
            return ValueTask.CompletedTask;
        }

        private void ReleaseHeader()
        {
            opening?.Dispose();
            opening = null;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent MPEG-2 elementary reader operations are not supported.");
            }
        }
    }
}
