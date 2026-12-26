// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Writes one program of AVC/AAC/MP2/MP3 access units in globally nondecreasing decode order.
    /// Borrows its output stream and input packets. A failed write faults the writer; partial output must be discarded.</summary>
    public partial class MpegTsWriter : IContainerWriter
    {
        private const int MaximumStreams = 16;
        internal const long PcrInterval = 3600;
        internal const long TableInterval = 9000;
        private const long PcrLead = 9000;
        internal const int MaximumPesHeaderBytes = 9 + 2 * 5;
        internal static readonly TimeBase Clock = new(1, 90000);
        private Stream destination;
        private readonly MediaBufferAllocator allocator;
        private readonly MpegTsWriteOptions options;
        private readonly MpegTsTrack[] tracks;
        private readonly byte[] streamTypes;
        private readonly MpegTsTrack clockTrack;
        private readonly WritableMediaBuffer scratch;
        private readonly long timestampOffset;
        private readonly long maximumGap;
        private long? lastDecodeTime;
        private long? lastPcr;
        private long? lastTables;
        private int patCounter = 15;
        private int pmtCounter = 15;
        private int busy;
        private bool completed;
        private bool faulted;
        private bool disposed;
        private bool segmentPending;
        private bool alignedSegment;
        private readonly HashSet<int> finishedTracks = [];

        /// <summary>Bytes successfully written by this instance, including tables and clock packets across segment boundaries.</summary>
        public long BytesWritten { get; private set; }

        private MpegTsWriter(Stream destination, MediaBufferAllocator allocator, MpegTsWriteOptions options, MpegTsTrack[] tracks)
        {
            this.destination = destination;
            this.allocator = allocator;
            this.options = options;
            this.tracks = tracks;
            streamTypes = tracks.Select(track => track.Type).ToArray();
            clockTrack = tracks.FirstOrDefault(track => track.Type == 0x1B) ?? tracks[0];
            timestampOffset = new MediaTimestamp(options.TimestampOffset.Value, options.TimestampOffset.TimeBase)
                .Rescale(Clock, TimestampRounding.NearestEven).Value;
            maximumGap = new MediaTimestamp(options.MaximumTimestampGap.Value, options.MaximumTimestampGap.TimeBase)
                .Rescale(Clock, TimestampRounding.NearestEven).Value;
            if (maximumGap == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "The maximum timestamp gap is below the TS clock resolution.");
            }
            scratch = allocator.Allocate(MpegTsPacket.Size + MaximumPesHeaderBytes);
        }

        /// <summary>Checks one track declaration independently of packet timing and content.</summary>
        public static string? GetUnsupportedReason(EncodedStreamInfo stream, MediaBufferAllocator allocator,
            MpegTsWriteOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(allocator);
            try
            {
                _ = CreateTracks([stream], allocator, options ?? new());
                return null;
            }
            catch (NotSupportedException error)
            {
                return error.Message;
            }
        }

        public static MpegTsWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams,
            MediaBufferAllocator allocator, MpegTsWriteOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite)
            {
                throw new ArgumentException("The TS destination must be writable.", nameof(destination));
            }
            options ??= new();
            return new(destination, allocator, options, CreateTracks(streams, allocator, options));
        }

        internal static MpegTsTrack[] CreateTracks(IReadOnlyList<EncodedStreamInfo> streams,
            MediaBufferAllocator allocator, MpegTsWriteOptions options)
        {
            options.Validate();
            if (streams.Count is < 1 or > MaximumStreams)
            {
                throw new NotSupportedException("The TS writer requires one to sixteen streams.");
            }
            HashSet<int> indices = [];
            MpegTsTrack[] tracks = new MpegTsTrack[streams.Count];
            for (int index = 0; index < streams.Count; index++)
            {
                EncodedStreamInfo stream = streams[index];
                ArgumentNullException.ThrowIfNull(stream);
                if (!indices.Add(stream.StreamIndex))
                {
                    throw new ArgumentException("TS stream indices must be unique.", nameof(streams));
                }
                if (stream.Configuration.Length > options.MaximumConfigurationBytes)
                {
                    throw new NotSupportedException("The stream configuration exceeds the TS byte limit.");
                }
                tracks[index] = new(stream, index, allocator, options.MaximumConfigurationBytes);
            }
            return tracks;
        }

        public ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default) =>
            WritePacketCoreAsync(packet, false, cancellationToken);

        private async ValueTask WritePacketCoreAsync(MediaPacket packet, bool finalTrackPacket, CancellationToken cancellationToken)
        {
            Enter();
            bool success = false;
            try
            {
                EnsureWritable();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                MpegTsTrack track = FindTrack(packet);
                (long pts, long dts) = ValidatePacket(track, packet);
                using MediaBuffer framed = track.Frame(packet, allocator, options.MaximumPacketBytes, out bool idr);
                ValidateTrackBoundary(track, idr);
                await WritePesAsync(track, framed, pts, dts, idr, finalTrackPacket, cancellationToken).ConfigureAwait(false);
                success = true;
            }
            finally
            {
                FinishOperation(success);
            }
        }

        private MpegTsTrack FindTrack(MediaPacket packet)
        {
            MpegTsTrack track = tracks.FirstOrDefault(candidate => candidate.StreamIndex == packet.StreamIndex)
                ?? throw new ArgumentException("The packet stream is not configured in this TS program.", nameof(packet));
            if (finishedTracks.Contains(packet.StreamIndex))
            {
                throw new InvalidOperationException("The track has already written its final segment packet.");
            }
            return track;
        }

        private (long Presentation, long Decode) ValidatePacket(MpegTsTrack track, MediaPacket packet)
        {
            if (packet.Data.Length > options.MaximumPacketBytes)
            {
                throw new NotSupportedException("The input packet exceeds the TS byte limit.");
            }
            long presentation = Timestamp(packet.PresentationTime);
            long decode = Timestamp(packet.DecodeTime);
            if (presentation < decode || decode < PcrLead || track.LastDecodeTime >= decode || lastDecodeTime > decode ||
                (lastDecodeTime.HasValue && decode - lastDecodeTime.Value > maximumGap))
            {
                throw new InvalidDataException("TS packets require ordered decode times, PTS >= DTS and a sufficient timeline offset without excessive gaps.");
            }
            return (presentation, decode);
        }

        private void ValidateTrackBoundary(MpegTsTrack track, bool idr)
        {
            if (track.Type == 0x1B && !track.LastDecodeTime.HasValue && !idr)
            {
                throw new InvalidDataException("Each AVC track must start with an IDR access unit.");
            }
            if (segmentPending && (track != clockTrack || (track.Type == 0x1B && !idr)))
            {
                throw new InvalidDataException("A new TS segment must start with the program's clock track and, for AVC, an IDR access unit.");
            }
        }

        private async ValueTask WritePesAsync(MpegTsTrack track, MediaBuffer framed, long pts, long dts, bool idr,
            bool finalTrackPacket, CancellationToken cancellationToken)
        {
            long clock = dts - PcrLead;
            await PrepareClockAsync(track, clock, idr, cancellationToken).ConfigureAwait(false);
            long? pcr = track == clockTrack && (!lastPcr.HasValue || clock > lastPcr.Value) ? clock : null;
            bool randomAccess = idr && (track != clockTrack || pcr.HasValue);
            bool discontinuity = initialDiscontinuity && !track.LastDecodeTime.HasValue && (track != clockTrack || !lastPcr.HasValue);
            int headerLength = MpegTsPes.Write(scratch.Memory.Span[MpegTsPacket.Size..], track.PesStreamId,
                framed.Memory.Length, pts, dts, track.Type == 0x1B);
            await WritePesPacketsAsync(track, framed, headerLength, pcr, randomAccess, discontinuity,
                finalTrackPacket, cancellationToken).ConfigureAwait(false);
            if (finalTrackPacket)
            {
                finishedTracks.Add(track.StreamIndex);
            }
            track.LastDecodeTime = dts;
            lastDecodeTime = dts;
            segmentPending = false;
        }

        private async ValueTask PrepareClockAsync(MpegTsTrack track, long clock, bool idr, CancellationToken cancellationToken)
        {
            if (!lastTables.HasValue || segmentPending)
            {
                await WriteTablesAsync(clock, cancellationToken).ConfigureAwait(false);
            }
            if (!lastPcr.HasValue && track != clockTrack)
            {
                await WriteClockAsync(clock, cancellationToken).ConfigureAwait(false);
            }
            while (lastPcr.HasValue && clock - lastPcr.Value > PcrInterval)
            {
                await WriteClockAsync(lastPcr.Value + PcrInterval, cancellationToken).ConfigureAwait(false);
            }
            if (!segmentPending && ((lastTables.HasValue && clock - lastTables.Value >= TableInterval) || idr))
            {
                await WriteTablesAsync(clock, cancellationToken).ConfigureAwait(false);
            }
        }

        private async ValueTask WritePesPacketsAsync(MpegTsTrack track, MediaBuffer framed, int headerLength,
            long? pcr, bool randomAccess, bool discontinuity, bool finalTrackPacket, CancellationToken cancellationToken)
        {
            int offset = 0;
            int total = checked(headerLength + framed.Memory.Length);
            int packetsRemaining = finalTrackPacket
                ? AlignedPacketCount(total, MpegTsPacket.MinimumAdaptationBytes(pcr, randomAccess, discontinuity), track.Counter) : 0;
            while (offset < total)
            {
                cancellationToken.ThrowIfCancellationRequested();
                track.Counter = (track.Counter + 1) & 15;
                int payloadLimit = finalTrackPacket ? total - offset - (--packetsRemaining) : MpegTsPacket.PayloadSize;
                int count = FillPesPacket(track, framed.Memory.Span, headerLength, offset, pcr,
                    randomAccess, discontinuity, payloadLimit);
                await WriteScratchAsync(cancellationToken).ConfigureAwait(false);
                if (pcr.HasValue)
                {
                    lastPcr = pcr.Value;
                }
                pcr = null;
                randomAccess = false;
                discontinuity = false;
                offset += count;
            }
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            bool success = false;
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!completed)
                {
                    EnsureWritable();
                    if (!lastDecodeTime.HasValue || segmentPending)
                    {
                        throw new InvalidOperationException("An empty TS program cannot be completed.");
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                    if (alignedSegment)
                    {
                        if (tracks.Any(track => track.LastDecodeTime.HasValue && !finishedTracks.Contains(track.StreamIndex)))
                        {
                            throw new InvalidOperationException("Every populated track must mark its final segment packet.");
                        }
                        while (patCounter != 15 || pmtCounter != 15)
                        {
                            await WriteTablesAsync(lastTables!.Value, cancellationToken).ConfigureAwait(false);
                        }
                    }
                    await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
                    completed = true;
                    scratch.Dispose();
                }
                success = true;
            }
            finally
            {
                FinishOperation(success);
            }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            disposed = true;
            scratch.Dispose();
            Volatile.Write(ref busy, 0);
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }

        private int FillPesPacket(MpegTsTrack track, ReadOnlySpan<byte> data, int headerLength, int offset,
            long? pcr, bool randomAccess, bool discontinuity, int payloadLimit)
        {
            Span<byte> payload = stackalloc byte[MpegTsPacket.PayloadSize];
            int capacity = MpegTsPacket.PayloadSize - MpegTsPacket.MinimumAdaptationBytes(pcr, randomAccess, discontinuity);
            int count = Math.Min(Math.Min(capacity, payloadLimit), headerLength + data.Length - offset);
            int headerBytes = Math.Clamp(headerLength - offset, 0, count);
            if (headerBytes != 0)
            {
                scratch.Memory.Span.Slice(MpegTsPacket.Size + offset, headerBytes).CopyTo(payload);
            }
            data.Slice(Math.Max(0, offset - headerLength), count - headerBytes).CopyTo(payload[headerBytes..]);
            return MpegTsPacket.Payload(scratch.Memory.Span[..MpegTsPacket.Size], track.Pid, track.Counter,
                offset == 0, payload[..count], pcr, randomAccess, discontinuity);
        }

        private async ValueTask WriteTablesAsync(long clock, CancellationToken cancellationToken)
        {
            bool discontinuity = initialDiscontinuity && !lastTables.HasValue;
            patCounter = (patCounter + 1) & 15;
            MpegTsTables.Pat(scratch.Memory.Span[..MpegTsPacket.Size], patCounter, discontinuity);
            await WriteScratchAsync(cancellationToken).ConfigureAwait(false);
            pmtCounter = (pmtCounter + 1) & 15;
            MpegTsTables.Pmt(scratch.Memory.Span[..MpegTsPacket.Size], pmtCounter, clockTrack.Pid, streamTypes, discontinuity);
            await WriteScratchAsync(cancellationToken).ConfigureAwait(false);
            lastTables = clock;
        }

        private async ValueTask WriteClockAsync(long clock, CancellationToken cancellationToken)
        {
            if (!lastTables.HasValue || clock - lastTables.Value >= TableInterval)
            {
                await WriteTablesAsync(clock, cancellationToken).ConfigureAwait(false);
            }
            MpegTsPacket.Clock(scratch.Memory.Span[..MpegTsPacket.Size], clockTrack.Pid, clockTrack.Counter, clock,
                initialDiscontinuity && !lastPcr.HasValue);
            await WriteScratchAsync(cancellationToken).ConfigureAwait(false);
            lastPcr = clock;
        }

        private async ValueTask WriteScratchAsync(CancellationToken cancellationToken)
        {
            if (options.MaximumOutputBytes is long limit && BytesWritten > limit - MpegTsPacket.Size)
            {
                throw new InvalidDataException("The next transport packet would exceed the MPEG-TS output byte limit.");
            }
            await destination.WriteAsync(scratch.Memory[..MpegTsPacket.Size], cancellationToken).ConfigureAwait(false);
            BytesWritten = checked(BytesWritten + MpegTsPacket.Size);
        }

        private long Timestamp(MediaTimestamp? value) => checked((value ?? throw new InvalidDataException("TS packets require explicit PTS and DTS."))
            .Rescale(Clock, TimestampRounding.NearestEven).Value + timestampOffset);

        private void EnsureWritable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted)
            {
                throw new InvalidOperationException("The TS writer is completed or faulted.");
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent TS writer operations are not supported.");
            }
        }

        private void FinishOperation(bool success)
        {
            if (!success && !completed && !disposed)
            {
                faulted = true;
                scratch.Dispose();
            }
            Volatile.Write(ref busy, 0);
        }
    }
}
