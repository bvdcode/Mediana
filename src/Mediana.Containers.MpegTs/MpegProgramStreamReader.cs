// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramStreamReader : IContainerReader, IContainerStreamMetadataProvider, IBorrowedPacketReader
    {
        private readonly MpegProgramInput input;
        private readonly MpegProgramTracks tracks;
        private readonly Queue<MediaPacket> packets;
        private readonly MpegSystemsTrack[] descriptions;
        private bool disposed;
        private bool faulted;
        private int busy;

        private MpegProgramStreamReader(MpegProgramInput input, MpegProgramTracks tracks, Queue<MediaPacket> packets)
        {
            this.input = input;
            this.tracks = tracks;
            this.packets = packets;
            descriptions = tracks.Values.Select(track => track.Description).OrderBy(track => track.Stream.StreamIndex).ToArray();
            Streams = Array.AsReadOnly(descriptions.Select(track => track.Stream).ToArray());
            Info = new("mpegps", streamInfo: descriptions.Select(track => track.DescribeOpening()));
        }

        public ContainerInfo Info { get; }
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        public static async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            ContainerStreamSelection? selection, int discoveryBytes, CancellationToken token)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(discoveryBytes);
            MpegProgramInput input = new(source, allocator);
            MpegProgramTracks tracks = new(selection);
            Queue<MediaPacket> packets = [];
            bool transferred = false;
            try
            {
                using (MpegProgramOpening opening = new(allocator))
                {
                    while (true)
                    {
                        int size = await input.ReadUnitAsync(token).ConfigureAwait(false);
                        if (size == 0) { break; }
                        MpegSystemsTrack? track = ParseUnit(input, input.Available.Span[..size], 0, tracks, opening, out MediaPacketView view);
                        input.Advance(size);
                        if (track is null) { continue; }
                        MediaPacket packet = view.Retain();
                        packets.Enqueue(packet);
                        bool ready = opening.Observe(track, packet.Data.Span);
                        if (ready && (selection is not null || opening.Complete) || input.Position >= discoveryBytes)
                        {
                            break;
                        }
                    }
                    opening.CompleteHeaders();
                }
                if (tracks.Count == 0)
                {
                    throw new InvalidDataException("No recognized media packets were found in the MPEG program stream.");
                }
                token.ThrowIfCancellationRequested();
                MpegProgramStreamReader reader = new(input, tracks, packets);
                transferred = true;
                return reader;
            }
            finally
            {
                if (!transferred) { await MediaResourceCleanup.DisposeAllAsync(packets, input).ConfigureAwait(false); }
            }
        }

        private static MpegSystemsTrack? ParseUnit(MpegProgramInput input, ReadOnlySpan<byte> unit, int offset,
            MpegProgramTracks tracks, MpegProgramOpening? opening, out MediaPacketView packet)
        {
            packet = default;
            int id = unit[3];
            if (id == 0xbb) { opening?.ReadSystemHeader(unit[6..]); }
            if (id == 0xbc) { tracks.ReadProgramMap(unit[6..]); }
            if (id is not (0xbd or >= 0xc0 and <= 0xef)) { return null; }
            MpegPesHeader header = MpegPesHeader.Read(unit);
            ReadOnlySpan<byte> data = unit[header.HeaderLength..];
            MpegProgramTrack? stream = tracks.GetTrack(header.StreamId, data, out int skip);
            if (stream is not { Selected: true } || data.Length == skip) { return null; }
            MpegSystemsTrack track = stream.Description;
            (MediaTimestamp? presentation, MediaTimestamp? decode) =
                header.Pts.HasValue ? track.ResolveTiming(header) : default;
            packet = new(track.Stream.StreamIndex, input, offset + header.HeaderLength + skip, data[skip..], presentation, decode);
            return track;
        }

        public StreamMetadata? GetStreamMetadata(int streamIndex)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, descriptions.Length);
            return descriptions[streamIndex].Metadata;
        }

        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                BeginRead(cancellationToken);
                if (packets.TryDequeue(out MediaPacket? buffered))
                {
                    faulted = false;
                    return buffered;
                }
                while (true)
                {
                    int size = await input.ReadUnitAsync(cancellationToken).ConfigureAwait(false);
                    if (size == 0)
                    {
                        faulted = false;
                        return null;
                    }
                    if (ConsumeUnit(size, out MediaPacketView view))
                    {
                        MediaPacket packet = view.Retain();
                        faulted = false;
                        return packet;
                    }
                }
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public async ValueTask<bool> VisitPacketsAsync(Func<MediaPacketView, bool> visit, CancellationToken cancellationToken)
        {
            Enter();
            try
            {
                BeginRead(cancellationToken);
                while (packets.TryDequeue(out MediaPacket? buffered))
                {
                    using (buffered)
                    {
                        if (!visit(new(buffered)))
                        {
                            faulted = false;
                            return false;
                        }
                    }
                    cancellationToken.ThrowIfCancellationRequested();
                }
                while (VisitBuffered(visit, cancellationToken, out int required))
                {
                    if (required == MpegProgramInput.UnboundedVideo)
                    {
                        int size = await input.ReadUnboundedAsync(cancellationToken).ConfigureAwait(false);
                        if (ConsumeUnit(size, out MediaPacketView view) && !visit(view)) { break; }
                    }
                    else if (!await input.FillAsync(required, cancellationToken).ConfigureAwait(false))
                    {
                        input.EnsureEndOfStream();
                        faulted = false;
                        return true;
                    }
                }
                faulted = false;
                return false;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private bool VisitBuffered(Func<MediaPacketView, bool> visit, CancellationToken token, out int size)
        {
            ReadOnlySpan<byte> available = input.Available.Span;
            int offset = 0;
            token.ThrowIfCancellationRequested();
            while (MpegProgramInput.TryReadUnit(available, out size))
            {
                if (TryParsePacket(available[..size], offset, out MediaPacketView view) && !visit(view))
                {
                    input.Advance(offset + size);
                    return false;
                }
                token.ThrowIfCancellationRequested();
                offset += size;
                available = available[size..];
            }
            input.Advance(offset);
            return true;
        }

        private bool ConsumeUnit(int size, out MediaPacketView view)
        {
            bool found = TryParsePacket(input.Available.Span[..size], 0, out view);
            input.Advance(size);
            return found;
        }

        private bool TryParsePacket(ReadOnlySpan<byte> unit, int offset, out MediaPacketView view)
        {
            MpegSystemsTrack? track = ParseUnit(input, unit, offset, tracks, null, out view);
            return track is not null && view.StreamIndex < descriptions.Length;
        }

        private void BeginRead(CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            if (faulted) { throw new InvalidOperationException("The MPEG program stream failed during a read."); }
            faulted = true;
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent MPEG program stream operations are not supported.");
            }
        }

        public async ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                if (disposed) { return; }
                disposed = true;
                await MediaResourceCleanup.DisposeAllAsync(packets, input).ConfigureAwait(false);
                packets.Clear();
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
