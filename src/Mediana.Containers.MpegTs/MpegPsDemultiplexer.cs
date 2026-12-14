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
        private readonly Dictionary<int, MpegProgramTrack> tracks = [];
        private readonly Dictionary<int, int> streamTypes = [];
        private bool selected;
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
                if (header[0] != 0 || header[1] != 0 || header[2] != 1 || header[3] < 0xb9)
                {
                    throw new InvalidDataException("Invalid MPEG program stream start code.");
                }
                int id = header[3];
                if (id == 0xba)
                {
                    offset += ReadPackLength(header);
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
                    await ReadProgramMapAsync(offset + 6, size, token).ConfigureAwait(false);
                }
                else if (id is 0xbd or >= 0xc0 and <= 0xef)
                {
                    MpegPesHeader pes = MpegPesHeader.Read(header);
                    if (pes.PayloadLength is null && id < 0xe0)
                    {
                        throw new InvalidDataException("Only video can use an unbounded MPEG PES length.");
                    }
                    ReadOnlySpan<byte> prefix = id == 0xbd ? window.Span.Slice(pes.HeaderLength, Math.Min(4, pes.PayloadLength!.Value)) : [];
                    MpegProgramTrack? track = GetTrack(pes.StreamId, prefix, out int skip);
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

        private MpegProgramTrack? GetTrack(int key, ReadOnlySpan<byte> prefix, out int skip)
        {
            skip = 0;
            MediaKind kind;
            string? codec;
            string framing;
            if (key == 0xbd)
            {
                if (prefix.Length < 4) { return null; }
                int substream = prefix[0];
                (codec, framing) = substream switch
                {
                    >= 0x80 and <= 0x87 => ("ac3", "ac3.syncframes"),
                    >= 0x88 and <= 0x8f => ("dts", "dts.syncframes"),
                    _ => (null, string.Empty)
                };
                kind = MediaKind.Audio;
                skip = 4;
                key = key << 8 | substream;
            }
            else if (key >= 0xe0)
            {
                kind = MediaKind.Video;
                (codec, framing) = streamTypes.GetValueOrDefault(key) switch
                {
                    0x01 => ("mpeg1video", "mpeg1.video"),
                    0x10 => ("mpeg4-visual", "mpeg4.visual"),
                    0x1b => ("h264", "avc.annex-b"),
                    0x24 => ("hevc", "hevc.annex-b"),
                    0x02 => ("mpeg2video", "mpeg.video"),
                    _ => ("mpeg-video", "mpeg.video")
                };
            }
            else
            {
                kind = MediaKind.Audio;
                (codec, framing) = streamTypes.GetValueOrDefault(key) switch
                {
                    0x0f => ("aac", "aac.adts"),
                    0x11 => ("aac", "aac.latm"),
                    _ => ("mpeg-audio", "mpeg.audio")
                };
            }
            if (codec is null) { return null; }
            if (!tracks.TryGetValue(key, out MpegProgramTrack? track))
            {
                int index = tracks.Count;
                bool include = selection is null || !selected && kind == selection.Kind &&
                    (selection.StreamIndex is null || index == selection.StreamIndex);
                selected |= include;
                track = new(new(index, kind, codec, framing), include && mode == MpegSystemsReadMode.Complete);
                tracks.Add(key, track);
            }
            return track;
        }

        private async ValueTask ReadProgramMapAsync(long offset, int length, CancellationToken token)
        {
            if (length < 10) { throw new InvalidDataException("Truncated MPEG program stream map."); }
            ReadOnlyMemory<byte> window = await source.ReadAsync(offset, length, token).ConfigureAwait(false);
            ReadOnlySpan<byte> map = window.Span[..length];
            if ((map[0] & 0x80) == 0) { return; }
            int start = 4 + BinaryPrimitives.ReadUInt16BigEndian(map[2..]);
            if (start > map.Length - 6) { throw new InvalidDataException("Invalid MPEG program stream map descriptors."); }
            int size = BinaryPrimitives.ReadUInt16BigEndian(map[start..]);
            int position = start + 2;
            int end = position + size;
            if (end != map.Length - 4) { throw new InvalidDataException("Invalid MPEG program stream map length."); }
            while (position < end)
            {
                if (end - position < 4) { throw new InvalidDataException("Truncated MPEG program stream map entry."); }
                int descriptors = BinaryPrimitives.ReadUInt16BigEndian(map[(position + 2)..]);
                if (descriptors > end - position - 4)
                {
                    throw new InvalidDataException("MPEG program stream map entry exceeds its declared length.");
                }
                if (tracks.ContainsKey(map[position + 1]) &&
                    streamTypes.GetValueOrDefault(map[position + 1]) != map[position])
                {
                    throw new NotSupportedException("The MPEG program stream map changes an active stream type.");
                }
                streamTypes[map[position + 1]] = map[position];
                position += 4 + descriptors;
            }
        }

        private async ValueTask<long> ReadUnboundedAsync(MpegProgramTrack track, long offset,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            while (offset < length)
            {
                int minimum = (int)Math.Min(length - offset, 4);
                ReadOnlyMemory<byte> window = await source.ReadAsync(offset, minimum, token).ConfigureAwait(false);
                int next = FindPacketStart(window.Span);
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

        private static int FindPacketStart(ReadOnlySpan<byte> data)
        {
            int cursor = 0;
            while (cursor <= data.Length - 4)
            {
                int next = data[cursor..^1].IndexOf((ReadOnlySpan<byte>)[0, 0, 1]);
                if (next < 0) { break; }
                cursor += next;
                if (data[cursor + 3] >= 0xb9) { return cursor; }
                cursor += 3;
            }
            return -1;
        }

        private static int ReadPackLength(ReadOnlySpan<byte> pack)
        {
            if (pack.Length >= 12 && (pack[4] & 0xf0) == 0x20) { return 12; }
            if (pack.Length >= 14 && (pack[4] & 0xc0) == 0x40)
            {
                int length = 14 + (pack[13] & 7);
                if (length <= pack.Length) { return length; }
            }
            throw new InvalidDataException("Invalid MPEG program stream pack header.");
        }
    }
}
