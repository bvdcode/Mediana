// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegPsDemultiplexer(MpegProgramWindow source, ContainerStreamSelection? selection,
        MediaBufferAllocator allocator, MpegSystemsReadMode mode) : IMpegSystemsCursor
    {
        private readonly long length = source.Length;
        private readonly MpegProgramTracks tracks = new(selection, mode);
        private long offset;

        public long Position => offset;
        public IEnumerable<MpegSystemsTrack> Tracks => tracks.Values.Select(track => track.Description);

        public static async ValueTask<IContainerReader> OpenAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, MpegSystemsReadMode mode, ContainerStreamSelection? selection, CancellationToken token)
        {
            if (mode == MpegSystemsReadMode.Progressive)
            {
                return await MpegSystemsReader.OpenProgressiveAsync(source, allocator, "mpegps",
                    input => new MpegPsDemultiplexer(input, selection, allocator, mode), selection, token).ConfigureAwait(false);
            }
            using MpegProgramWindow window = new(source, allocator);
            MpegPsDemultiplexer demultiplexer = new(window, selection, allocator, mode);
            try
            {
                await demultiplexer.ScanAsync(window.Length, null, token).ConfigureAwait(false);
                if (demultiplexer.tracks.Count == 0)
                {
                    throw new InvalidDataException("No recognized media packets were found in the MPEG program stream.");
                }
                return MpegSystemsIndexedReader.CreateProgram(source, allocator, demultiplexer.tracks.Values, token);
            }
            finally
            {
                MediaResourceCleanup.DisposeAll(demultiplexer.tracks.Values);
            }
        }

        public async ValueTask<bool> ReadBatchAsync(List<MpegSystemsPacket> destination, CancellationToken token)
        {
            long end = offset + Math.Min(length - offset, source.Capacity);
            await ScanAsync(end, destination, token).ConfigureAwait(false);
            return offset < length;
        }

        private async ValueTask ScanAsync(long until, List<MpegSystemsPacket>? destination, CancellationToken token)
        {
            while (offset < until)
            {
                int count = (int)Math.Min(MpegPesHeader.MaximumHeaderLength + 4, length - offset);
                if (count < 4) { throw new InvalidDataException("The MPEG program stream ends inside a start code."); }
                ReadOnlyMemory<byte> window = await source.ReadAsync(offset, count, token).ConfigureAwait(false);
                ReadOnlySpan<byte> header = window.Span[..count];
                int id = MpegProgramSyntax.ReadId(header);
                if (id == 0xba)
                {
                    offset += MpegProgramSyntax.ReadPackLength(header);
                    continue;
                }
                if (id == 0xb9)
                {
                    offset += 4;
                    continue;
                }
                if (count < 6) { throw new InvalidDataException("Truncated MPEG system packet header."); }
                int size = BinaryPrimitives.ReadUInt16BigEndian(header[4..]);
                long end = offset + 6 + size;
                if (end > length) { throw new InvalidDataException("The MPEG system packet exceeds its source."); }
                if (id == 0xbc)
                {
                    if (size == 0) { throw new InvalidDataException("Empty MPEG program stream map."); }
                    ReadOnlyMemory<byte> map = await source.ReadAsync(offset + 6, size, token).ConfigureAwait(false);
                    tracks.ReadProgramMap(map.Span[..size]);
                }
                else if (id is 0xbd or >= 0xc0 and <= 0xef)
                {
                    MpegPesHeader pes = MpegPesHeader.Read(header);
                    if (pes.PayloadLength is null && id < 0xe0)
                    {
                        throw new InvalidDataException("Only video can use an unbounded MPEG PES length.");
                    }
                    ReadOnlySpan<byte> prefix = id == 0xbd ? window.Span.Slice(pes.HeaderLength, Math.Min(4, pes.PayloadLength!.Value)) : [];
                    MpegProgramTrack? track = tracks.GetTrack(pes.StreamId, prefix, out int skip);
                    if (track is not null)
                    {
                        if (pes.PayloadLength is null)
                        {
                            end = await ReadUnboundedAsync(track, offset + pes.HeaderLength, allocator, token).ConfigureAwait(false);
                        }
                        MpegSystemsPacket? packet = track.Description.AddContiguous(offset, end, pes, skip);
                        if (packet is not null)
                        {
                            if (destination is not null) { destination.Add(packet); }
                            else if (pes.PayloadLength is null) { track.Append(packet); }
                            else { await track.ReadAsync(packet, source, allocator, token).ConfigureAwait(false); }
                        }
                    }
                }
                offset = end;
            }
        }

        private async ValueTask<long> ReadUnboundedAsync(MpegProgramTrack track, long offset,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            while (offset < length)
            {
                int minimum = (int)Math.Min(length - offset, 4);
                ReadOnlyMemory<byte> window = await source.ReadAsync(offset, minimum, token).ConfigureAwait(false);
                int next = MpegProgramSyntax.FindPacketStart(window.Span);
                if (next >= 0)
                {
                    track.Consume(window.Span[..next], allocator);
                    return offset + next;
                }
                int count = length - offset == window.Length ? window.Length : window.Length - 3;
                track.Consume(window.Span[..count], allocator);
                offset += count;
            }
            return length;
        }
    }
}
