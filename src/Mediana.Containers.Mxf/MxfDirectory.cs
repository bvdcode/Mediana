// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfDirectory(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IDisposable
    {
        private const int TypicalKlvHeaderBytes = 20;
        private const int MetadataReadAhead = 64 * 1024;
        private const ulong Partition = 0x060e2b3402050100;
        private const ulong LocalSet = 0x060e2b3402530100;
        private const ulong Essence = 0x060e2b3401020100;
        private readonly Dictionary<(uint Body, uint Number), PagedIndex<MxfExtent>> elements = [];
        private readonly Dictionary<Guid, MxfLocalSet> sets = [];
        private readonly List<MxfLocalSet> indexes = [];
        private readonly HashSet<ushort> tags = [];
        private ReadOnlyMemory<byte> window;
        private long windowStart;
        private readonly List<WritableMediaBuffer> storage = [];

        internal bool IsAtom { get; private set; }

        internal static bool IsHeader(ReadOnlySpan<byte> prefix) =>
            prefix.Length >= 16 && Registry(prefix) == Partition &&
            BinaryPrimitives.ReadUInt32BigEndian(prefix[8..]) == 0x0d010201 &&
            prefix[12] == 1 && prefix[13] == 2 && prefix[14] is >= 1 and <= 4 && prefix[15] == 0;

        private static ulong Registry(ReadOnlySpan<byte> key) =>
            BinaryPrimitives.ReadUInt64BigEndian(key) & 0xffffffffffffff00;

        internal async ValueTask ScanAsync(long length, CancellationToken token)
        {
            using WritableMediaBuffer scratch = allocator.Allocate(80);
            Memory<byte> header = scratch.Memory;
            uint body = 0;
            ulong headerBytes = 0;
            bool acceptMetadata = true;
            bool closed = false;
            for (long position = 0; position < length;)
            {
                token.ThrowIfCancellationRequested();
                long start = position;
                MxfKlvHeader klv = await ReadHeaderAsync(position, length, header, token).ConfigureAwait(false);
                (ulong registry, uint category, uint item, position, ulong size) = klv;
                if (registry == Partition && category == 0x0d010201 &&
                    (item & 0xffff00ff) is 0x01020000 or 0x01030000 or 0x01040000)
                {
                    if (size < 80)
                    {
                        throw new InvalidDataException("Incomplete MXF partition pack.");
                    }
                    await source.ReadExactlyAtAsync(position, header, token).ConfigureAwait(false);
                    body = BinaryPrimitives.ReadUInt32BigEndian(header.Span[60..]);
                    if ((item >> 16) == 0x0102)
                    {
                        IsAtom = header.Span[76] == 0x10;
                        if (!IsAtom && (header.Span[76] != 1 || header.Span[77] != 1))
                        {
                            throw new NotSupportedException("Expected MXF OP1a or OP-Atom.");
                        }
                    }
                    bool isClosed = (byte)(item >> 8) is 2 or 4;
                    acceptMetadata = !closed || isClosed;
                    headerBytes = BinaryPrimitives.ReadUInt64BigEndian(header.Span[32..]);
                    closed |= isClosed && headerBytes != 0;
                }
                else if (registry == Partition && category == 0x0d010201 && item == 0x01050100)
                {
                    // ST 377-1 measures HeaderByteCount from the primer key, including any trailing fill.
                    ulong primerBytes = (ulong)(position - start) + size;
                    if (acceptMetadata && headerBytes > primerBytes && headerBytes <= (ulong)(length - start) &&
                        headerBytes - primerBytes <= MetadataReadAhead)
                    {
                        windowStart = position + (long)size;
                        window = await ReadValueAsync(windowStart, (int)(headerBytes - primerBytes), token).ConfigureAwait(false);
                    }
                }
                else if (registry == Essence && category == 0x0d010301 && size > 0)
                {
                    if (!elements.TryGetValue((body, item), out PagedIndex<MxfExtent>? extents))
                    {
                        extents = new(allocator);
                        elements.Add((body, item), extents);
                    }
                    extents.Add(new(position, (long)size));
                }
                else if (registry == LocalSet)
                {
                    bool index = category == 0x0d010201 && item == 0x01100100;
                    if (index || acceptMetadata && category == 0x0d010101 && (item & 0xffff00ff) == 0x01010000)
                    {
                        if (size is < 4 or > int.MaxValue)
                        {
                            throw new InvalidDataException("Invalid MXF local set length.");
                        }
                        long offset = position - windowStart;
                        ReadOnlyMemory<byte> value = offset >= 0 && offset <= window.Length - (int)size
                            ? window.Slice((int)offset, (int)size)
                            : await ReadValueAsync(position, (int)size, token).ConfigureAwait(false);
                        AddSet(new((byte)(item >> 8), value, tags), index);
                    }
                }
                position += (long)size;
            }
        }

        private async ValueTask<MxfKlvHeader> ReadHeaderAsync(long position, long length, Memory<byte> header,
            CancellationToken token)
        {
            if (length - position < 17)
            {
                throw new InvalidDataException("Truncated MXF KLV header.");
            }
            int prefix = (int)Math.Min(length - position, TypicalKlvHeaderBytes);
            long relative = position - windowStart;
            ReadOnlyMemory<byte> key;
            if (relative >= 0 && relative <= window.Length - prefix)
            {
                key = window.Slice((int)relative, prefix);
            }
            else
            {
                await source.ReadExactlyAtAsync(position, header[..prefix], token).ConfigureAwait(false);
                key = header[..prefix];
            }
            if (position == 0 && !IsHeader(key.Span))
            {
                throw new InvalidDataException("Missing MXF header partition.");
            }
            ulong registry = Registry(key.Span);
            uint category = BinaryPrimitives.ReadUInt32BigEndian(key.Span[8..]);
            uint item = BinaryPrimitives.ReadUInt32BigEndian(key.Span[12..]);
            position += 17;
            ulong size = key.Span[16];
            if (size >= 128)
            {
                int width = (int)(size & 127);
                if (width is 0 or > 8 || width > length - position)
                {
                    throw new InvalidDataException("Invalid MXF BER length.");
                }
                if (width > prefix - 17)
                {
                    int extra = width + 17 - prefix;
                    await source.ReadExactlyAtAsync(position - 17 + prefix, header.Slice(prefix, extra), token).ConfigureAwait(false);
                    key.Span.CopyTo(header.Span);
                    key = header[..(prefix + extra)];
                }
                size = 0;
                foreach (byte octet in key.Span.Slice(17, width))
                {
                    size = (size << 8) | octet;
                }
                position += width;
            }
            if (size > (ulong)(length - position))
            {
                throw new InvalidDataException("The MXF KLV value exceeds the file.");
            }
            return new(registry, category, item, position, size);
        }

        private async ValueTask<ReadOnlyMemory<byte>> ReadValueAsync(long position, int size, CancellationToken token)
        {
            WritableMediaBuffer value = allocator.AllocateForOverwrite(size);
            storage.Add(value);
            await source.ReadExactlyAtAsync(position, value.Memory, token).ConfigureAwait(false);
            return value.Memory;
        }

        private void AddSet(MxfLocalSet set, bool index)
        {
            if (index)
            {
                indexes.Add(set);
            }
            else if (set.Has(0x3c0a))
            {
                sets[set.Reference(0x3c0a)] = set;
            }
        }

        internal IEnumerable<MxfLocalSet> Sets => sets.Values;
        internal MxfLocalSet Resolve(Guid id) => sets.TryGetValue(id, out MxfLocalSet? set)
            ? set : throw new InvalidDataException("Unresolved MXF metadata reference.");

        internal PagedIndex<MxfExtent>? Find(uint body, uint number) => elements.GetValueOrDefault((body, number));

        internal IEnumerable<MxfLocalSet> Indexes(uint body, uint index) => indexes
            .Where(set => set.UInt32(0x3f07) == body && set.UInt32(0x3f06) == index)
            .OrderBy(set => set.Int64(0x3f0c));

        public void Dispose()
        {
            foreach (PagedIndex<MxfExtent> extents in elements.Values) { extents.Dispose(); }
            foreach (WritableMediaBuffer buffer in storage) { buffer.Dispose(); }
        }
    }
}
