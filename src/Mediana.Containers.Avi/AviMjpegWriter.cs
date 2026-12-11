// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Avi
{
    internal class AviMjpegWriter(Stream destination, int streamIndex, VideoFormat format,
        MediaBufferAllocator allocator) : IContainerWriter
    {
        private static readonly byte[] Padding = [0];
        private readonly long start = destination.Position;
        private readonly byte[] header = new byte[AviMuxHeaders.PrefixBytes];
        private readonly MediaBufferBuilder index = new(allocator);
        private MediaTimestamp origin;
        private TimeBase frameClock;
        private uint frames;
        private uint movieBytes;
        private uint largestPacket;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int busy;

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                (MediaTimestamp time, MediaDuration duration) = ValidatePacket(packet);
                bool first = frames == 0;
                TimeBase clock = first ? GetFrameClock(duration) : frameClock;
                if (!first && (new MediaTimestamp(duration.Value, duration.TimeBase) != new MediaTimestamp(1, clock) ||
                    !HasExpectedTime(time, origin, frames, clock)))
                {
                    throw new InvalidDataException("AVI Motion JPEG packets must have a contiguous constant frame rate.");
                }
                uint size = (uint)packet.Data.Length;
                ulong nextMovieBytes = (ulong)movieBytes + AviMuxHeaders.ChunkBytes + size + (size & 1);
                long nextIndexBytes = (long)index.Length + AviMuxHeaders.IndexEntryBytes;
                if (GetRiffSize(nextMovieBytes, (ulong)nextIndexBytes) > uint.MaxValue)
                {
                    throw new NotSupportedException("The output exceeds the size that one classic RIFF AVI segment can represent.");
                }
                AviMuxHeaders.WriteIndexEntry(index.Append(AviMuxHeaders.IndexEntryBytes, 4096), movieBytes + 4, size);
                bool committed = false;
                try
                {
                    if (first)
                    {
                        AviMuxHeaders.WritePrefix(header, format, clock, 0, 0, 0, 0);
                        await destination.WriteAsync(header, cancellationToken).ConfigureAwait(false);
                    }
                    AviMuxHeaders.WritePacketStart(header, size);
                    await destination.WriteAsync(header.AsMemory(0, AviMuxHeaders.ChunkBytes), cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(packet.Data, cancellationToken).ConfigureAwait(false);
                    if ((size & 1) != 0)
                    {
                        await destination.WriteAsync(Padding, cancellationToken).ConfigureAwait(false);
                    }
                    if (first)
                    {
                        origin = time;
                        frameClock = clock;
                    }
                    frames++;
                    movieBytes = (uint)nextMovieBytes;
                    largestPacket = Math.Max(largestPacket, size);
                    committed = true;
                }
                finally
                {
                    if (!committed) { Fault(); }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                cancellationToken.ThrowIfCancellationRequested();
                if (frames == 0) { throw new InvalidDataException("AVI output requires at least one picture."); }
                bool committed = false;
                try
                {
                    AviMuxHeaders.WriteIndexStart(header, (uint)index.Length);
                    await destination.WriteAsync(header.AsMemory(0, AviMuxHeaders.ChunkBytes), cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(index.Memory, cancellationToken).ConfigureAwait(false);
                    long end = destination.Position;
                    uint riffSize = checked((uint)GetRiffSize(movieBytes, (ulong)index.Length));
                    AviMuxHeaders.WritePrefix(header, format, frameClock, riffSize, movieBytes, frames, largestPacket);
                    destination.Position = start;
                    await destination.WriteAsync(header, cancellationToken).ConfigureAwait(false);
                    destination.Position = end;
                    index.Dispose();
                    completed = true;
                    committed = true;
                }
                finally
                {
                    if (!committed) { Fault(); }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private (MediaTimestamp Time, MediaDuration Duration) ValidatePacket(MediaPacket packet)
        {
            if (packet.StreamIndex != streamIndex || packet.IsKeyFrame is false ||
                packet.PresentationTime is not MediaTimestamp time ||
                packet.DecodeTime is MediaTimestamp decode && decode != time ||
                packet.Duration is not MediaDuration { Value: > 0 } duration)
            {
                throw new InvalidDataException("An AVI Motion JPEG packet requires a stream index, equal decode and presentation times and a positive duration.");
            }
            ReadOnlySpan<byte> data = packet.Data.Span;
            if (data.Length < 4 || data[0] != 255 || data[1] != 216 || data[^2] != 255 || data[^1] != 217)
            {
                throw new InvalidDataException("An AVI Motion JPEG packet must contain a complete JPEG picture.");
            }
            return (time, duration);
        }

        private static TimeBase GetFrameClock(MediaDuration duration)
        {
            MediaTimestamp reduced = new MediaTimestamp(duration.Value, duration.TimeBase).ReduceClock();
            Int128 numerator = (Int128)reduced.Value * reduced.TimeBase.Numerator;
            if (numerator > int.MaxValue)
            {
                throw new NotSupportedException("The AVI frame duration does not fit the supported stream clock.");
            }
            return new((int)numerator, reduced.TimeBase.Denominator);
        }

        private static bool HasExpectedTime(MediaTimestamp time, MediaTimestamp origin, uint index, TimeBase clock)
        {
            Int128 differenceNumerator = (Int128)time.Value * time.TimeBase.Numerator * origin.TimeBase.Denominator -
                (Int128)origin.Value * origin.TimeBase.Numerator * time.TimeBase.Denominator;
            Int128 expected = (Int128)index * clock.Numerator * time.TimeBase.Denominator * origin.TimeBase.Denominator;
            return expected % clock.Denominator == 0 && expected / clock.Denominator == differenceNumerator;
        }

        private static ulong GetRiffSize(ulong movieBytes, ulong indexBytes) => AviMuxHeaders.PrefixBytes + movieBytes + indexBytes;

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent AVI writer calls are not supported.");
            }
        }

        private void EnsureOpen()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted) { throw new InvalidOperationException("The AVI writer is finished or failed."); }
        }

        private void Fault()
        {
            faulted = true;
            index.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    index.Dispose();
                    GC.SuppressFinalize(this);
                }
                return ValueTask.CompletedTask;
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
