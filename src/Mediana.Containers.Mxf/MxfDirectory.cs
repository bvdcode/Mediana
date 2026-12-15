// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfDirectory(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IDisposable
    {
        private const ulong Partition = 0x060e2b3402050100;
        private const ulong LocalSet = 0x060e2b3402530100;
        private const ulong Essence = 0x060e2b3401020100;
        private readonly Dictionary<(uint Body, uint Number), PagedIndex<MxfExtent>> elements = [];
        private readonly Dictionary<Guid, MxfLocalSet> sets = [];
        private readonly List<MxfLocalSet> indexes = [];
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
            bool acceptMetadata = true;
            bool closed = false;
            for (long position = 0; position < length;)
            {
                token.ThrowIfCancellationRequested();
                if (length - position < 17)
                {
                    throw new InvalidDataException("Truncated MXF KLV header.");
                }
                await source.ReadExactlyAtAsync(position, header[..17], token).ConfigureAwait(false);
                if (position == 0 && !IsHeader(header.Span))
                {
                    throw new InvalidDataException("Missing MXF header partition.");
                }
                ulong registry = Registry(header.Span);
                uint category = BinaryPrimitives.ReadUInt32BigEndian(header.Span[8..]);
                uint item = BinaryPrimitives.ReadUInt32BigEndian(header.Span[12..]);
                position += 17;
                ulong size = header.Span[16];
                if (size >= 128)
                {
                    int width = (int)(size & 127);
                    if (width is 0 or > 8 || width > length - position)
                    {
                        throw new InvalidDataException("Invalid MXF BER length.");
                    }
                    await source.ReadExactlyAtAsync(position, header[..width], token).ConfigureAwait(false);
                    size = 0;
                    foreach (byte octet in header.Span[..width])
                    {
                        size = (size << 8) | octet;
                    }
                    position += width;
                }
                if (size > (ulong)(length - position))
                {
                    throw new InvalidDataException("The MXF KLV value exceeds the file.");
                }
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
                    closed |= isClosed && BinaryPrimitives.ReadUInt64BigEndian(header.Span[32..]) != 0;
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
                        await ReadSetAsync(position, (long)size, (byte)(item >> 8), index, token).ConfigureAwait(false);
                    }
                }
                position += (long)size;
            }
        }

        private async ValueTask ReadSetAsync(long position, long size, byte kind, bool index, CancellationToken token)
        {
            if (size is < 4 or > int.MaxValue)
            {
                throw new InvalidDataException("Invalid MXF local set length.");
            }
            WritableMediaBuffer value = allocator.Allocate((int)size);
            storage.Add(value);
            await source.ReadExactlyAtAsync(position, value.Memory, token).ConfigureAwait(false);
            MxfLocalSet set = new(kind, value.Memory);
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
