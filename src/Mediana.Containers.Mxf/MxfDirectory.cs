// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfDirectory(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IDisposable
    {
        private const int MetadataReadAhead = 64 * 1024;
        private readonly Dictionary<(uint Body, uint Number), PagedIndex<MxfExtent>> elements = [];
        private readonly Dictionary<Guid, MxfLocalSet> sets = [];
        private readonly List<MxfLocalSet> indexes = [];
        private readonly HashSet<ushort> tags = [];
        private readonly List<WritableMediaBuffer> storage = [];

        internal bool IsAtom { get; private set; }

        internal static bool IsHeader(ReadOnlySpan<byte> prefix) =>
            prefix.Length >= 16 && MxfKlvHeader.ReadKey(prefix).IsHeader;

        internal async ValueTask ScanAsync(long length, CancellationToken token)
        {
            using WritableMediaBuffer scratch = allocator.Allocate(MxfPartitionPack.PrefixBytes);
            MxfKlvReader reader = new(source, scratch.Memory);
            MxfPartitionPack partition = default;
            uint index = 0;
            MxfIndexedBody? indexed = null;
            bool acceptMetadata = true;
            bool closed = false;
            for (long position = 0; position < length;)
            {
                token.ThrowIfCancellationRequested();
                MxfKlvHeader klv = await reader.ReadHeaderAsync(position, length, token).ConfigureAwait(false);
                if (index != 0 && klv.IsContainerItem)
                {
                    indexed = MxfIndexedBody.Create(Indexes(partition.Body, index).ToArray(), position, length);
                    index = 0;
                }
                if (klv.IsPartition)
                {
                    indexed = null;
                    index = 0;
                    partition = await reader.ReadPartitionAsync(klv, token).ConfigureAwait(false);
                    if (klv.IsHeader)
                    {
                        IsAtom = partition.IsAtom;
                        if (!IsAtom && !partition.IsOp1a)
                        {
                            throw new NotSupportedException("Expected MXF OP1a or OP-Atom.");
                        }
                    }
                    acceptMetadata = !closed || klv.IsClosed;
                    closed |= klv.IsClosed && partition.HeaderBytes != 0;
                    if (!IsAtom && klv.IsBody && klv.IsClosed && partition.HasBodyStart && partition.HeaderBytes == 0 &&
                        partition.HasIndexFooter(klv.End, length))
                    {
                        index = await ReadFooterIndexAsync(reader, position, partition.Footer, length, token).ConfigureAwait(false);
                        if (index != 0) { length = partition.Footer; }
                    }
                }
                else if (klv.IsPrimer && acceptMetadata)
                {
                    // ST 377-1 measures HeaderByteCount from the primer key, including any trailing fill.
                    ulong primerBytes = (ulong)(klv.End - position);
                    ulong bytes = partition.HeaderBytes;
                    if (bytes > primerBytes && bytes <= (ulong)(length - position) && bytes - primerBytes <= MetadataReadAhead)
                    {
                        ReadOnlyMemory<byte> window = await ReadValueAsync(klv.End, (int)(bytes - primerBytes), token).ConfigureAwait(false);
                        reader.SetMetadataWindow(klv.End, window);
                    }
                }
                else if (klv.IsEssence)
                {
                    if (klv.Size == 0)
                    {
                        indexed = null;
                    }
                    else
                    {
                        PagedIndex<MxfExtent> extents = AddElement(partition.Body, klv);
                        if (indexed is not null && !indexed.Map(position, klv.Item, extents)) { indexed = null; }
                    }
                }
                else if (klv.IsIndex || klv.IsMetadata && acceptMetadata)
                {
                    await ReadLocalSetAsync(reader, klv, token).ConfigureAwait(false);
                }
                position = klv.End;
                if (indexed is not null && position >= indexed.SecondUnit)
                {
                    if (position == indexed.SecondUnit)
                    {
                        position = await indexed.ReadRemainingAsync(reader, token).ConfigureAwait(false);
                    }
                    indexed = null;
                }
            }
        }

        private PagedIndex<MxfExtent> AddElement(uint body, MxfKlvHeader klv)
        {
            if (!elements.TryGetValue((body, klv.Item), out PagedIndex<MxfExtent>? extents))
            {
                extents = new(allocator);
                elements.Add((body, klv.Item), extents);
            }
            extents.Add(new(klv.Offset, klv.Size));
            return extents;
        }

        private async ValueTask<uint> ReadFooterIndexAsync(MxfKlvReader reader, long body, long footer,
            long length, CancellationToken token)
        {
            MxfKlvHeader pack = await reader.ReadHeaderAsync(footer, length, token, probeFooter: true).ConfigureAwait(false);
            if (!pack.IsFooter || !pack.IsClosed) { return 0; }
            MxfPartitionPack partition = await reader.ReadPartitionAsync(pack, token).ConfigureAwait(false);
            if (partition.Index == 0 || partition.Offset != footer || partition.Previous != body ||
                partition.HeaderBytes != 0 || partition.Body != 0)
            {
                return 0;
            }
            for (long position = pack.End; position < length;)
            {
                token.ThrowIfCancellationRequested();
                MxfKlvHeader klv = await reader.ReadHeaderAsync(position, length, token).ConfigureAwait(false);
                if (klv.IsPartition || klv.IsEssence)
                {
                    throw new InvalidDataException("Unexpected partition or essence in the MXF footer.");
                }
                if (klv.IsIndex) { await ReadLocalSetAsync(reader, klv, token).ConfigureAwait(false); }
                position = klv.End;
            }
            return partition.Index;
        }

        private async ValueTask ReadLocalSetAsync(MxfKlvReader reader, MxfKlvHeader klv, CancellationToken token)
        {
            if (klv.Size is < 4 or > int.MaxValue)
            {
                throw new InvalidDataException("Invalid MXF local set length.");
            }
            int size = (int)klv.Size;
            ReadOnlyMemory<byte> value = reader.Cached(klv.Offset, size);
            if (value.IsEmpty)
            {
                value = await ReadValueAsync(klv.Offset, size, token).ConfigureAwait(false);
            }
            AddSet(new((byte)(klv.Item >> 8), value, tags), klv.IsIndex);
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
