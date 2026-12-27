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
