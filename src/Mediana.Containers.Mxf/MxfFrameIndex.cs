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

        private MxfFrameIndex(MxfLocalSet segment)
        {
            Start = segment.Int64(0x3f0c);
            entries = segment.Batch(0x3f0a, out entryStride);
            deltas = segment.Batch(0x3f09, out deltaStride);
            slices = segment.Get(0x3f08, 1)[0];
            if (deltaStride < DeltaBytes || entryStride < EntryBytes + sizeof(uint) * slices)
            {
                throw new InvalidDataException("Incomplete MXF frame or delta index entries.");
            }
        }

        internal long Start { get; }
        internal int Count => entries.Length / entryStride;

        internal static MxfFrameIndex? Read(MxfLocalSet segment)
        {
            if (!segment.Has(0x3f0d) || segment.Has(0x3f05) && segment.UInt32(0x3f05) != 0 ||
                !segment.Has(0x3f09) || !segment.Has(0x3f0a) || !segment.Has(0x3f08))
            {
                return null;
            }
            MxfFrameIndex index = new(segment);
            return index.Count > 0 && index.Count == segment.Int64(0x3f0d) ? index : null;
        }

        internal long UnitOffset(int unit) =>
            BinaryPrimitives.ReadInt64BigEndian(entries.Span[(unit * entryStride + 3)..]);

        // ST 377-1 §11.1.4 associates delta entries with elements by their first edit unit keys.
        internal int FindElement(long offset)
        {
            for (int i = 0; i < deltas.Length / deltaStride; i++)
            {
                if (ElementOffset(0, i) == offset) { return i; }
            }
            return -1;
        }

        internal long ElementOffset(int unit, int element)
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
                int position = unit * entryStride + EntryBytes + (slice - 1) * sizeof(uint);
                offset += BinaryPrimitives.ReadUInt32BigEndian(entries.Span[position..]);
            }
            return offset;
        }
    }
}
