// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfPictureIndex(PagedIndex<MxfPacket> packets)
    {
        private long delay;

        internal async ValueTask<(byte[] Configuration, long Delay)> BuildAsync(MxfTrackSource track,
            MxfEssence essence, IRandomAccessByteSource source, MediaBufferAllocator allocator, bool atom, CancellationToken token)
        {
            bool avc = essence.Codec == "h264";
            bool clip = atom && track.Elements.Count == 1;
            if (clip)
            {
                SplitClip(track, essence.IsIntra, token);
            }
            else
            {
                for (long i = 0; i < track.Elements.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    Append(track.Elements[i], essence.IsIntra);
                }
            }
            if (avc)
            {
                byte[] opening = await ReadAvcAsync(source, allocator, token).ConfigureAwait(false);
                return (opening, delay);
            }
            if (!essence.IsIntra)
            {
                ApplyTemporalOffsets(track, token);
            }
            return ([], delay);
        }

        private void Append(MxfExtent extent, bool intra)
        {
            if (extent.Length is <= 0 or > int.MaxValue)
            {
                throw new InvalidDataException("Invalid MXF picture length.");
            }
            packets.Add(new(extent.Offset, (int)extent.Length, intra ? packets.Count : -1, 1, intra));
        }

        private void SplitClip(MxfTrackSource track, bool intra, CancellationToken token)
        {
            MxfExtent clip = track.Elements[0];
            long previous = -1;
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
                        Append(new(clip.Offset + offset, size), intra);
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
                    if (previous >= 0) { Append(new(clip.Offset + previous, next - previous), intra); }
                    previous = next;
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
            if (previous < clip.Length) { Append(new(clip.Offset + previous, clip.Length - previous), intra); }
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

        private void ApplyTemporalOffsets(MxfTrackSource track, CancellationToken token)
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

        private async ValueTask<byte[]> ReadAvcAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            CancellationToken token)
        {
            using AvcHeaderProbe probe = new(source.ReadExactlyAtAsync, allocator);
            AvcParameterSets parameters = new(default);
            AvcPresentationIndex order = new(Publish);
            byte[] opening = [];
            for (long i = 0; i < packets.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                MxfPacket packet = packets[i];
                parameters.BeginPacket();
                H264SliceHeader picture = await probe.ReadAsync(packet.Offset, packet.Length, i == 0, parameters, token).ConfigureAwait(false);
                if (picture.Layout.IsField)
                {
                    throw new NotSupportedException("MXF AVC indexing requires complete frame pictures.");
                }
                if (i == 0) { opening = parameters.SaveOpening(); }
                packets.Replace(i, packet with { Key = picture.IsIdr && parameters.CanRestart(picture) });
                order.Add(i, picture);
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
