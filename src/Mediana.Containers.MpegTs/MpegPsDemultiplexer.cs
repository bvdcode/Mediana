// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegPsDemultiplexer(MpegProgramWindow source, ContainerStreamSelection? selection,
        MediaBufferAllocator allocator)
    {
        private readonly long length = source.Length;
        private readonly MpegProgramTracks tracks = new(selection);
        private long offset;

        public static async ValueTask<IContainerReader> OpenAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, ContainerStreamSelection? selection, CancellationToken token)
        {
            using MpegProgramWindow window = new(source, allocator);
            MpegPsDemultiplexer demultiplexer = new(window, selection, allocator);
            try
            {
                await demultiplexer.ScanAsync(source.IsPartial, token).ConfigureAwait(false);
                if (demultiplexer.tracks.Count == 0)
                {
                    if (source.IsPartial) { throw new EndOfStreamException("No complete media packet has arrived yet."); }
                    throw new InvalidDataException("No recognized media packets were found in the MPEG program stream.");
                }
                return MpegSystemsIndexedReader.CreateProgram(source, allocator, demultiplexer.tracks.Values, token);
            }
            finally
            {
                MediaResourceCleanup.DisposeAll(demultiplexer.tracks.Values);
            }
        }

        private async ValueTask ScanAsync(bool partial, CancellationToken token)
        {
            while (offset < length)
            {
                int count = (int)Math.Min(MpegPesHeader.MaximumHeaderLength + 4, length - offset);
                ReadOnlyMemory<byte> window = await source.ReadAsync(offset, count, token).ConfigureAwait(false);
                ReadOnlySpan<byte> header = window.Span[..count];
                MpegProgramInput.TryReadUnit(header, out int unitLength);
                long end = offset + unitLength;
                if (end > length)
                {
                    if (partial && (count >= 4 || header is [0] or [0, 0] or [0, 0, 1])) { break; }
                    throw new InvalidDataException("The MPEG program stream ends inside a system packet.");
                }
                int id = header[3];
                if (id == 0xbc)
                {
                    int size = unitLength - 6;
                    if (size == 0) { throw new InvalidDataException("Empty MPEG program stream map."); }
                    ReadOnlyMemory<byte> map = await source.ReadAsync(offset + 6, size, token).ConfigureAwait(false);
                    tracks.ReadProgramMap(map.Span[..size]);
                }
                else if (id is 0xbd or >= 0xc0 and <= 0xef)
                {
                    if (partial && unitLength == MpegProgramInput.UnboundedVideo)
                    {
                        if (!MpegProgramInput.TryReadUnboundedStart(header, out int start)) { break; }
                        end = await ReadUnboundedAsync(null, offset + start, token).ConfigureAwait(false);
                        if (end == length) { break; }
                        window = await source.ReadAsync(offset, count, token).ConfigureAwait(false);
                        header = window.Span[..count];
                    }
                    MpegPesHeader pes = MpegPesHeader.Read(header);
                    ReadOnlySpan<byte> prefix = id == 0xbd ? window.Span.Slice(pes.HeaderLength, Math.Min(4, pes.PayloadLength!.Value)) : [];
                    MpegProgramTrack? track = tracks.GetTrack(pes.StreamId, prefix, out int skip);
                    if (track is not null)
                    {
                        bool streamed = pes.PayloadLength is null && !partial;
                        if (streamed)
                        {
                            end = await ReadUnboundedAsync(track, offset + pes.HeaderLength, token).ConfigureAwait(false);
                        }
                        MpegSystemsPacket? packet = track.Description.AddContiguous(offset, end, pes, skip);
                        if (packet is not null)
                        {
                            if (streamed) { track.Append(packet); }
                            else { await track.ReadAsync(packet, source, allocator, token).ConfigureAwait(false); }
                        }
                    }
                }
                offset = end;
            }
        }

        private async ValueTask<long> ReadUnboundedAsync(MpegProgramTrack? track, long offset, CancellationToken token)
        {
            while (offset < length)
            {
                int minimum = (int)Math.Min(length - offset, 4);
                ReadOnlyMemory<byte> window = await source.ReadAsync(offset, minimum, token).ConfigureAwait(false);
                int next = MpegProgramSyntax.FindPacketStart(window.Span);
                if (next >= 0)
                {
                    track?.Consume(window.Span[..next], allocator);
                    return offset + next;
                }
                int count = length - offset == window.Length ? window.Length : window.Length - 3;
                track?.Consume(window.Span[..count], allocator);
                offset += count;
            }
            return length;
        }
    }
}
