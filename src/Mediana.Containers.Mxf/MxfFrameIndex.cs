// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Containers.Mxf
{
    internal readonly record struct MxfFrameIndex
    {
        private const int EntryBytes = 11;
        private const int DeltaBytes = 6;
        private readonly ReadOnlyMemory<byte> entries;
        private readonly ReadOnlyMemory<byte> deltas;
        private readonly int entryStride;
        private readonly int deltaStride;
        private readonly int slices;
        private readonly uint unitBytes;

        private MxfFrameIndex(MxfLocalSet segment, uint unitBytes, long count)
        {
            Start = segment.Int64(0x3f0c);
            this.unitBytes = unitBytes;
            Count = count;
            if (unitBytes == 0)
            {
                entries = segment.Batch(0x3f0a, out entryStride);
                slices = segment.Get(0x3f08, 1)[0];
                if (entryStride < EntryBytes + sizeof(uint) * slices)
                {
                    throw new InvalidDataException("Incomplete MXF frame index entries.");
                }
            }
            deltas = segment.Batch(0x3f09, out deltaStride);
            if (deltaStride < DeltaBytes)
            {
                throw new InvalidDataException("Incomplete MXF delta index entries.");
            }
        }

        internal long Start { get; }
        internal long Count { get; }

        internal static MxfFrameIndex? Read(MxfLocalSet segment, long completeBodyBytes = 0)
        {
            if (!segment.Has(0x3f0d) || !segment.Has(0x3f09)) { return null; }
            long count = segment.Int64(0x3f0d);
            uint size = segment.Has(0x3f05) ? segment.UInt32(0x3f05) : 0;
            if (size > 0)
            {
                // ST 377-1 §11.1.9 permits a zero duration for a constant edit unit size.
                if (completeBodyBytes <= 0 || completeBodyBytes % size != 0 || segment.Int64(0x3f0c) != 0 ||
                    segment.Has(0x3f0a) || segment.Has(0x3f08) && segment.Get(0x3f08, 1)[0] != 0)
                {
                    return null;
                }
                long units = completeBodyBytes / size;
                return count == 0 || count == units ? new(segment, size, units) : null;
            }
            if (count <= 0 || !segment.Has(0x3f0a) || !segment.Has(0x3f08)) { return null; }
            MxfFrameIndex index = new(segment, 0, count);
            return count == index.entries.Length / index.entryStride ? index : null;
        }

        internal long UnitOffset(long unit) => unitBytes > 0
            ? checked(unit * unitBytes)
            : BinaryPrimitives.ReadInt64BigEndian(entries.Span[checked((int)unit * entryStride + 3)..]);

        // ST 377-1 §11.1.4 associates delta entries with elements by their first edit unit keys.
        internal int FindElement(long offset)
        {
            for (int i = 0; i < deltas.Length / deltaStride; i++)
            {
                if (ElementOffset(0, i) == offset) { return i; }
            }
            return -1;
        }

        internal long ElementOffset(long unit, int element)
        {
            if ((uint)element >= (uint)(deltas.Length / deltaStride))
            {
                throw new InvalidDataException("The MXF delta index omits a previously indexed element.");
            }
            ReadOnlySpan<byte> delta = deltas.Span[(element * deltaStride)..];
            int slice = delta[1];
            if (slice > slices)
            {
                throw new InvalidDataException("The MXF element refers to an unknown index slice.");
            }
            long offset = BinaryPrimitives.ReadUInt32BigEndian(delta[2..]);
            if (slice != 0)
            {
                int position = checked((int)unit * entryStride + EntryBytes + (slice - 1) * sizeof(uint));
                offset += BinaryPrimitives.ReadUInt32BigEndian(entries.Span[position..]);
            }
            return offset;
        }
    }
}
