// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class Mp2ElementaryReader(IByteSource source, MediaBufferAllocator allocator, byte[] headerBytes, Mp2FrameHeader opening)
        : IContainerReader, IContainerStreamMetadataProvider
    {
        private readonly TimeBase clock = new(1, opening.SampleRate);
        private long samples;
        private int busy;
        private bool ended;
        private bool faulted;
        private bool disposed;

        public ContainerInfo Info { get; } = new("mp2");
        public IReadOnlyList<EncodedStreamInfo> Streams { get; } = Mp2Track.CreateElementaryStream(opening, headerBytes, StreamFormats.Mp2);

        public StreamMetadata GetStreamMetadata(int streamIndex)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNotEqual(streamIndex, 0);
            return Mp2Track.CreateMetadata(opening);
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (faulted) { throw new InvalidOperationException("The Layer II reader has failed."); }
                cancellationToken.ThrowIfCancellationRequested();
                if (!ended && samples != 0)
                {
                    ended = !await ReadHeaderAsync(cancellationToken).ConfigureAwait(false);
                }
                if (ended)
                {
                    succeeded = true;
                    return null;
                }
                Mp2FrameHeader header = Mp2FrameHeader.Read(headerBytes);
                if (!opening.MatchesStream(header))
                {
                    throw new NotSupportedException("Layer II sampling format changes require a new stream.");
                }
                using WritableMediaBuffer writable = allocator.Allocate(header.FrameBytes);
                headerBytes.CopyTo(writable.Span);
                await source.ReadExactlyAsync(writable.Memory[Mp2FrameHeader.HeaderBytes..], cancellationToken).ConfigureAwait(false);
                MediaTimestamp timestamp = new(samples, clock);
                MediaDuration duration = new(Mp2FrameHeader.SamplesPerFrame, clock);
                samples = checked(samples + duration.Value);
                using MediaBuffer data = writable.Publish();
                MediaPacket packet = new(0, data, timestamp, timestamp, duration);
                succeeded = true;
                return packet;
            }
            finally
            {
                if (!succeeded) { faulted = true; }
                Volatile.Write(ref busy, 0);
            }
        }

        private async ValueTask<bool> ReadHeaderAsync(CancellationToken cancellationToken)
        {
            int read = await source.ReadAsync(headerBytes, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if ((uint)read > headerBytes.Length)
            {
                throw new InvalidDataException("The source returned an invalid header length.");
            }
            if (read == 0)
            {
                return false;
            }
            await source.ReadExactlyAsync(headerBytes.AsMemory(read), cancellationToken).ConfigureAwait(false);
            return true;
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try { disposed = true; }
            finally { Volatile.Write(ref busy, 0); }
            return ValueTask.CompletedTask;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent Layer II reader operations are not supported.");
            }
        }
    }
}
