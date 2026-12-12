// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaVideoWriter : IContainerWriter
    {
        private const uint ClusterId = 0x1F43B675;
        private const uint ClusterTimestampId = 0xE7;
        private const uint BlockGroupId = 0xA0;
        private const uint BlockId = 0xA1;
        private const uint BlockDurationId = 0x9B;
        private const int BlockPrefixBytes = 4;
        private const ulong MaximumSegmentSize = (1UL << 56) - 2;
        private readonly Stream destination;
        private readonly int streamIndex;
        private readonly VideoFormat format;
        private readonly ReadOnlyMemory<byte> codecPrivate;
        private readonly MediaBufferBuilder scratch;
        private readonly MediaBufferBuilder cues;
        private readonly EbmlOutput ebml;
        private readonly EbmlOutput cueOutput;
        private readonly MatroskaVideoMuxHeader header = new();
        private readonly byte[] patch = new byte[sizeof(ulong)];
        private long lastTimestamp = -1;
        private long endTimestamp;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int busy;

        internal MatroskaVideoWriter(Stream destination, int streamIndex, VideoFormat format, ReadOnlyMemory<byte> codecPrivate,
            MediaBufferAllocator allocator)
        {
            this.destination = destination;
            this.streamIndex = streamIndex;
            this.format = format;
            this.codecPrivate = codecPrivate;
            scratch = new(allocator);
            cues = new(allocator);
            ebml = new(scratch);
            cueOutput = new(cues);
        }

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                (long timestamp, long duration) = GetTiming(packet);
                bool committed = false;
                try
                {
                    if (lastTimestamp < 0)
                    {
                        scratch.Clear();
                        header.Write(ebml, destination.Position, format, codecPrivate.Span);
                        await destination.WriteAsync(scratch.Memory, cancellationToken).ConfigureAwait(false);
                    }
                    ulong position = (ulong)(destination.Position - header.SegmentStart);
                    WriteCue((ulong)timestamp, position);
                    WriteBlockPrefix((ulong)timestamp, (ulong)duration, packet.Data.Length);
                    await destination.WriteAsync(scratch.Memory, cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(packet.Data, cancellationToken).ConfigureAwait(false);
                    scratch.Clear();
                    ebml.WriteUnsigned(BlockDurationId, (ulong)duration);
                    await destination.WriteAsync(scratch.Memory, cancellationToken).ConfigureAwait(false);
                    lastTimestamp = timestamp;
                    endTimestamp = Math.Max(endTimestamp, timestamp + duration);
                    committed = true;
                }
                finally
                {
                    if (!committed)
                    {
                        Fault();
                    }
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
                if (lastTimestamp < 0)
                {
                    throw new InvalidDataException("Matroska output requires at least one picture.");
                }
                ulong cuesPosition = (ulong)(destination.Position - header.SegmentStart);
                ulong segmentSize = cuesPosition + (uint)cues.Length + (uint)EbmlOutput.ElementHeaderWidth(MatroskaVideoMuxHeader.CuesId, (uint)cues.Length);
                if (segmentSize > MaximumSegmentSize)
                {
                    throw new NotSupportedException("The Matroska Segment exceeds the maximum finite EBML size.");
                }
                bool committed = false;
                try
                {
                    scratch.Clear();
                    ebml.WriteElementHeader(MatroskaVideoMuxHeader.CuesId, (ulong)cues.Length);
                    await destination.WriteAsync(scratch.Memory, cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(cues.Memory, cancellationToken).ConfigureAwait(false);
                    long end = destination.Position;
                    await PatchWordAsync(header.CuesPositionOffset, cuesPosition, cancellationToken).ConfigureAwait(false);
                    await PatchWordAsync(header.DurationOffset, BitConverter.DoubleToUInt64Bits(endTimestamp), cancellationToken).ConfigureAwait(false);
                    destination.Position = header.SegmentSizeOffset;
                    EbmlOutput.WriteSize(patch, segmentSize);
                    await destination.WriteAsync(patch, cancellationToken).ConfigureAwait(false);
                    destination.Position = end;
                    ReleaseStorage();
                    completed = true;
                    committed = true;
                }
                finally
                {
                    if (!committed)
                    {
                        Fault();
                    }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private (long Timestamp, long Duration) GetTiming(MediaPacket packet)
        {
            if (packet.StreamIndex != streamIndex || packet.IsKeyFrame is not true || packet.Data.IsEmpty ||
                packet.PresentationTime is not MediaTimestamp { Value: >= 0 } time ||
                packet.DecodeTime is MediaTimestamp decode && decode != time ||
                packet.Duration is not MediaDuration { Value: > 0 } interval)
            {
                throw new InvalidDataException("Matroska FFV1 requires independent pictures with nonnegative timestamps and positive durations.");
            }
            TimeBase clock = MatroskaTrackClock.TimeBase;
            long timestamp = time.Rescale(clock, TimestampRounding.NearestEven).Value;
            long duration = new MediaTimestamp(interval.Value, interval.TimeBase).Rescale(clock, TimestampRounding.NearestEven).Value;
            if (duration <= 0 || timestamp <= lastTimestamp || timestamp > long.MaxValue - duration)
            {
                throw new InvalidDataException("The Matroska picture timing must increase and fit the nanosecond clock.");
            }
            return (timestamp, duration);
        }

        private void WriteBlockPrefix(ulong timestamp, ulong duration, int packetBytes)
        {
            ulong blockBytes = (ulong)packetBytes + BlockPrefixBytes;
            ulong groupBytes = blockBytes + (uint)EbmlOutput.ElementHeaderWidth(BlockId, blockBytes) +
                (uint)EbmlOutput.UnsignedElementWidth(BlockDurationId, duration);
            ulong clusterBytes = groupBytes + (uint)EbmlOutput.ElementHeaderWidth(BlockGroupId, groupBytes) +
                (uint)EbmlOutput.UnsignedElementWidth(ClusterTimestampId, timestamp);
            scratch.Clear();
            ebml.WriteElementHeader(ClusterId, clusterBytes);
            ebml.WriteUnsigned(ClusterTimestampId, timestamp);
            ebml.WriteElementHeader(BlockGroupId, groupBytes);
            ebml.WriteElementHeader(BlockId, blockBytes);
            ebml.WritePayload([0x81, 0, 0, 0]); // Track 1, relative timestamp 0, no lacing.
        }

        private void WriteCue(ulong timestamp, ulong clusterPosition)
        {
            int point = cueOutput.BeginMaster(0xBB);
            cueOutput.WriteUnsigned(0xB3, timestamp);
            int positions = cueOutput.BeginMaster(0xB7);
            cueOutput.WriteUnsigned(0xF7, MatroskaVideoMuxHeader.TrackNumber);
            cueOutput.WriteUnsigned(0xF1, clusterPosition);
            cueOutput.EndMaster(positions);
            cueOutput.EndMaster(point);
        }

        private async ValueTask PatchWordAsync(long position, ulong value, CancellationToken token)
        {
            destination.Position = position;
            BinaryPrimitives.WriteUInt64BigEndian(patch, value);
            await destination.WriteAsync(patch, token).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    ReleaseStorage();
                    GC.SuppressFinalize(this);
                }
            }
            finally { Volatile.Write(ref busy, 0); }
            return ValueTask.CompletedTask;
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("A Matroska write operation is already in progress.");
            }
        }

        private void EnsureOpen()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted)
            {
                throw new InvalidOperationException("The Matroska writer is no longer accepting packets.");
            }
        }

        private void Fault()
        {
            faulted = true;
            ReleaseStorage();
        }

        private void ReleaseStorage()
        {
            scratch.Dispose();
            cues.Dispose();
        }
    }
}
