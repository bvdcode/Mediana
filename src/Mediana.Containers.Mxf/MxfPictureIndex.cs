// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfPictureIndex(PagedIndex<MxfPacket> packets, MxfTrackSource track, MxfReadOptions options)
    {
        private readonly bool useTemporalOffsets = !track.Essence.IsIntra && !track.Essence.IsAvc;
        private long delay;
        internal long PayloadBytes { get; private set; }

        internal async ValueTask<(byte[] Configuration, long Delay)> BuildAsync(
            IRandomAccessByteSource source, MediaBufferAllocator allocator, bool atom, CancellationToken token)
        {
            bool clip = atom && track.Elements.Count == 1;
            if (clip)
            {
                SplitClip(token);
            }
            else if (!track.Essence.IsAvc)
            {
                for (long i = 0; i < track.Elements.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    Append(track.Elements[i]);
                }
            }
            if (track.Essence.IsAvc)
            {
                byte[] opening = await ReadAvcAsync(clip, source, allocator, token).ConfigureAwait(false);
                return (opening, delay);
            }
            if (useTemporalOffsets)
            {
                ApplyTemporalOffsets(token);
            }
            return ([], delay);
        }

        private void Append(MxfExtent extent, bool sequenceHeaderHint = false)
        {
            if (extent.Length is <= 0 or > int.MaxValue)
            {
                throw new InvalidDataException("Invalid MXF picture length.");
            }
            long presentation = useTemporalOffsets ? -1 : packets.Count;
            packets.Add(new(extent.Offset, (int)extent.Length, presentation, 1, track.Essence.IsIntra, sequenceHeaderHint));
            PayloadBytes = checked(PayloadBytes + extent.Length);
        }

        private void SplitClip(CancellationToken token)
        {
            const byte sequenceHeaderFlag = 0x40;
            MxfExtent clip = track.Elements[0];
            long previous = -1;
            bool sequenceHeader = false;
            foreach (MxfLocalSet segment in track.Indexes)
            {
                token.ThrowIfCancellationRequested();
                uint size = segment.UInt32(0x3f05);
                if (size != 0)
                {
                    if (track.Indexes.Count != 1 || clip.Length % size != 0)
                    {
                        throw new InvalidDataException("Inconsistent constant-size MXF edit units.");
                    }
                    for (long offset = 0; offset < clip.Length; offset += size)
                    {
                        token.ThrowIfCancellationRequested();
                        Append(new(clip.Offset + offset, size));
                    }
                    return;
                }
                ReadOnlySpan<byte> entries = Entries(segment, out int stride);
                for (int i = 0; i < entries.Length; i += stride)
                {
                    long next = BinaryPrimitives.ReadInt64BigEndian(entries[(i + 3)..]);
                    if (next <= previous || next > clip.Length || previous == -1 && next != 0)
                    {
                        throw new InvalidDataException("Invalid MXF clip edit unit offset.");
                    }
                    if (previous >= 0)
                    {
                        Append(new(clip.Offset + previous, next - previous), sequenceHeader);
                    }
                    previous = next;
                    sequenceHeader = (entries[i + 2] & sequenceHeaderFlag) != 0;
                }
            }
            if (previous == -1)
            {
                if (track.Declared?.Value != 1)
                {
                    throw new NotSupportedException("Clip-wrapped MXF pictures require an edit unit index.");
                }
                previous = 0;
            }
            if (previous < clip.Length)
            {
                Append(new(clip.Offset + previous, clip.Length - previous), sequenceHeader);
            }
        }

        private static ReadOnlySpan<byte> Entries(MxfLocalSet segment, out int stride)
        {
            ReadOnlyMemory<byte> entries = segment.Batch(0x3f0a, out stride);
            if (stride < 11)
            {
                throw new InvalidDataException("Incomplete MXF edit unit index entries.");
            }
            return entries.Span;
        }

        private void ApplyTemporalOffsets(CancellationToken token)
        {
            long position = 0;
            foreach (MxfLocalSet segment in track.Indexes)
            {
                token.ThrowIfCancellationRequested();
                if (segment.Int64(0x3f0c) != position || segment.Clock(0x3f0b) != track.Clock)
                {
                    throw new NotSupportedException("MXF picture indexing requires consecutive edit units at the track edit rate.");
                }
                ReadOnlySpan<byte> entries = Entries(segment, out int stride);
                for (int i = 0; i < entries.Length; i += stride)
                {
                    long coded = position + unchecked((sbyte)entries[i]);
                    if ((ulong)coded >= (ulong)packets.Count || position >= packets.Count || packets[coded].Presentation != -1)
                    {
                        throw new InvalidDataException("The MXF temporal offsets do not map to distinct coded pictures.");
                    }
                    Publish(coded, position);
                    byte flags = entries[i + 2];
                    bool key = (flags & 0x80) != 0 || (flags & 0x30) == 0;
                    packets.Replace(position, packets[position] with { Key = key });
                    position++;
                }
            }
            if (position != packets.Count)
            {
                throw new InvalidDataException("The MXF temporal index does not cover every MPEG picture.");
            }
        }

        private async ValueTask<byte[]> ReadAvcAsync(bool clip, IRandomAccessByteSource source,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            using MxfAvcHeaderProbe probe = new(source, allocator);
            AvcParameterSets parameters = new(default);
            AvcPresentationIndex order = new(Publish);
            byte[] opening = [];
            long count = clip ? packets.Count : track.Elements.Count;
            for (long element = 0; element < count; element++)
            {
                token.ThrowIfCancellationRequested();
                long packetIndex = clip ? element : packets.Count;
                if (!clip)
                {
                    MxfExtent extent = track.Elements[element];
                    if (extent.IncludesKey)
                    {
                        extent = await probe.ReadElementAsync(extent, track.TrackNumber, token).ConfigureAwait(false);
                        if (extent.Length == 0) { continue; }
                    }
                    Append(extent);
                }
                MxfPacket packet = packets[packetIndex];
                if (clip)
                {
                    await probe.PrepareClipAsync(packets, packetIndex, packet, options.CoalesceAvcHeaders, token).ConfigureAwait(false);
                }
                parameters.BeginPacket();
                H264SliceTiming picture = await probe.ReadAsync(packet.Offset, packet.Length, packetIndex == 0, parameters, token).ConfigureAwait(false);
                if (picture.IsField)
                {
                    throw new NotSupportedException("MXF AVC indexing requires complete frame pictures.");
                }
                if (packetIndex == 0) { opening = parameters.SaveOpening(); }
                bool key = picture.IsIdr && parameters.CanRestart(picture);
                if (key != packet.Key)
                {
                    packets.Replace(packetIndex, packet with { Key = key });
                }
                order.Add(packetIndex, picture);
            }
            order.Complete();
            return opening;
        }

        private void Publish(long coded, long display)
        {
            delay = Math.Max(delay, coded - display);
            packets.Replace(coded, packets[coded] with { Presentation = display });
        }
    }
}
