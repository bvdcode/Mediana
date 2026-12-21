// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    internal class MxfDirectory(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IDisposable
    {
        private const int MetadataReadAhead = 64 * 1024;
        private readonly Dictionary<(uint Body, uint Number), MxfElementIndex> elements = [];
        private readonly Dictionary<Guid, MxfLocalSet> sets = [];
        private readonly List<MxfLocalSet> indexes = [];
        private readonly HashSet<ushort> tags = [];
        private readonly List<WritableMediaBuffer> storage = [];

        private MxfTrackSource[]? tracks;
        internal List<MediaTag> Metadata { get; } = [];

        internal IReadOnlyList<MxfTrackSource> ResolveTracks()
        {
            if (tracks is not null) { return tracks; }
            Metadata.Clear();
            tracks = MxfTrackSource.Read(this, Metadata).ToArray();
            return tracks;
        }

        internal bool IsAtom { get; private set; }

        internal static bool IsHeader(ReadOnlySpan<byte> prefix) =>
            prefix.Length >= 16 && MxfKlvHeader.ReadKey(prefix).IsHeader;

        internal async ValueTask ScanAsync(long length, CancellationToken token)
        {
            using WritableMediaBuffer scratch = allocator.Allocate(MxfPartitionPack.PrefixBytes);
            MxfKlvReader reader = new(source, scratch.Memory);
            MxfPartitionPack partition = default;
            bool checkIndex = false;
            bool acceptMetadata = true;
            bool closed = false;
            for (long position = 0; position < length;)
            {
                token.ThrowIfCancellationRequested();
                MxfKlvHeader klv = await reader.ReadHeaderAsync(position, length, token).ConfigureAwait(false);
                if (checkIndex && klv.IsContainerItem)
                {
                    checkIndex = false;
                    MxfBodyPartition? chain = await MxfBodyPartition.ReadChainAsync(
                        reader, partition, position, length, token).ConfigureAwait(false);
                    if (chain is not null && klv.End <= chain.End)
                    {
                        chain.Opening = klv;
                        await ScanPartitionsAsync(reader, partition.Body, chain, token).ConfigureAwait(false);
                        return;
                    }
                }
                if (klv.IsPartition)
                {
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
                    checkIndex = !IsAtom && klv.IsClosed && partition.Offset == position && partition.HasBodyStart &&
                        partition.HasIndexFooter(klv.End, length);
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
                else if (klv.IsEssence && klv.Size > 0)
                {
                    AddElement(partition.Body, klv);
                }
                else if (klv.IsIndex || klv.IsMetadata && acceptMetadata)
                {
                    await ReadLocalSetAsync(reader, klv, token).ConfigureAwait(false);
                }
                position = klv.End;
            }
        }

        private async ValueTask<MxfLocalSet[]> ReadPartitionIndexesAsync(MxfKlvReader reader, uint body,
            MxfBodyPartition first, CancellationToken token)
        {
            uint index = first.Index;
            for (MxfBodyPartition? part = first.Next; part is not null; part = part.Next)
            {
                if (part.Index != 0) { index = part.Index; }
                while (part.Position < part.End)
                {
                    token.ThrowIfCancellationRequested();
                    MxfKlvHeader klv = await reader.ReadHeaderAsync(part.Position, part.End, token).ConfigureAwait(false);
                    if (klv.IsContainerItem)
                    {
                        if (part.Next is null) { throw new InvalidDataException("Unexpected essence in the MXF footer."); }
                        part.Opening = klv;
                        break;
                    }
                    if (klv.IsPartition) { throw new InvalidDataException("The MXF partition chain omits a partition."); }
                    if (klv.IsIndex) { await ReadLocalSetAsync(reader, klv, token).ConfigureAwait(false); }
                    part.Position = klv.End;
                }
            }

            return Indexes(body, index).ToArray();
        }

        private async ValueTask ScanPartitionsAsync(MxfKlvReader reader, uint body, MxfBodyPartition first,
            CancellationToken token)
        {
            MxfLocalSet[] segments = await ReadPartitionIndexesAsync(reader, body, first, token).ConfigureAwait(false);
            int segment = 0;
            for (MxfBodyPartition? part = first; part?.Next is not null; part = part.Next)
            {
                long position = part.Position;
                if (position == part.End) { continue; }
                MxfIndexedBody? indexed = MxfIndexedBody.Create(segments, ref segment, part, position);
                MxfKlvHeader klv = part.Opening;
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    if (klv.IsEssence)
                    {
                        MxfElementIndex? extents = klv.Size == 0 ? null : AddElement(body, klv);
                        if (extents is null || indexed is not null && !indexed.Map(position, klv.Item, extents))
                        {
                            indexed = null;
                        }
                    }
                    position = klv.End;
                    if (indexed is not null && position >= indexed.SecondUnit)
                    {
                        if (position == indexed.SecondUnit)
                        {
                            ResolveTracks();
                            position = await indexed.ReadRemainingAsync(reader, token).ConfigureAwait(false);
                        }
                        indexed = null;
                    }
                    if (position == part.End) { break; }
                    klv = await reader.ReadHeaderAsync(position, part.End, token).ConfigureAwait(false);
                    if (klv.IsPartition) { throw new InvalidDataException("The MXF partition chain omits a partition."); }
                }
            }
        }

        private MxfElementIndex AddElement(uint body, MxfKlvHeader klv)
        {
            if (!elements.TryGetValue((body, klv.Item), out MxfElementIndex? extents))
            {
                extents = new(allocator);
                elements.Add((body, klv.Item), extents);
                tracks = null;
            }
            extents.Add(new(klv.Offset, klv.Size));
            return extents;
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
            await source.ReadRequiredAtAsync(position, value.Memory, token).ConfigureAwait(false);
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

        internal MxfElementIndex? Find(uint body, uint number) => elements.GetValueOrDefault((body, number));

        internal IEnumerable<MxfLocalSet> Indexes(uint body, uint index) => indexes
            .Where(set => set.UInt32(0x3f07) == body && set.UInt32(0x3f06) == index)
            .OrderBy(set => set.Int64(0x3f0c));

        public void Dispose()
        {
            foreach (MxfElementIndex extents in elements.Values) { extents.Dispose(); }
            foreach (WritableMediaBuffer buffer in storage) { buffer.Dispose(); }
        }
    }
}
