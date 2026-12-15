// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Timing;

namespace Mediana.Containers.Mxf
{
    internal class MxfLocalSet
    {
        private readonly ReadOnlyMemory<byte> data;

        internal MxfLocalSet(byte kind, ReadOnlyMemory<byte> value, HashSet<ushort> tags)
        {
            Kind = kind;
            data = value;
            tags.Clear();
            while (!value.IsEmpty)
            {
                if (value.Length < 4)
                {
                    throw new InvalidDataException("Truncated MXF local tag.");
                }
                ushort tag = BinaryPrimitives.ReadUInt16BigEndian(value.Span);
                int length = BinaryPrimitives.ReadUInt16BigEndian(value.Span[2..]);
                value = value[4..];
                if (length > value.Length || !tags.Add(tag))
                {
                    throw new InvalidDataException($"Invalid MXF local item 0x{tag:X4}.");
                }
                value = value[length..];
            }
        }

        internal byte Kind { get; }
        internal bool Has(ushort tag) => TryFind(tag, out _);

        private bool TryFind(ushort tag, out ReadOnlyMemory<byte> value)
        {
            ReadOnlySpan<byte> bytes = data.Span;
            for (int i = 0; i < bytes.Length;)
            {
                int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 2)..]);
                if (BinaryPrimitives.ReadUInt16BigEndian(bytes[i..]) == tag)
                {
                    value = data.Slice(i + 4, length);
                    return true;
                }
                i += 4 + length;
            }
            value = default;
            return false;
        }

        internal ReadOnlySpan<byte> Get(ushort tag, int size)
        {
            if (!TryFind(tag, out ReadOnlyMemory<byte> field) || field.Length != size)
            {
                throw new InvalidDataException($"Missing or malformed MXF field 0x{tag:X4}.");
            }
            return field.Span;
        }

        internal Guid Reference(ushort tag) => new(Get(tag, 16));
        internal string Package(ushort tag) => Convert.ToHexString(Get(tag, 32));
        internal uint UInt32(ushort tag) => BinaryPrimitives.ReadUInt32BigEndian(Get(tag, 4));
        internal long Int64(ushort tag) => BinaryPrimitives.ReadInt64BigEndian(Get(tag, 8));

        internal TimeBase Clock(ushort tag)
        {
            ReadOnlySpan<byte> field = Get(tag, 8);
            int numerator = BinaryPrimitives.ReadInt32BigEndian(field);
            int denominator = BinaryPrimitives.ReadInt32BigEndian(field[4..]);
            if (numerator <= 0 || denominator <= 0)
            {
                throw new InvalidDataException("Invalid MXF edit or sample rate.");
            }
            return new(denominator, numerator);
        }

        internal ReadOnlyMemory<byte> Batch(ushort tag, out int stride)
        {
            if (!TryFind(tag, out ReadOnlyMemory<byte> value) || value.Length < 8)
            {
                throw new InvalidDataException($"Missing or incomplete MXF batch 0x{tag:X4}.");
            }
            uint count = BinaryPrimitives.ReadUInt32BigEndian(value.Span);
            stride = BinaryPrimitives.ReadInt32BigEndian(value.Span[4..]);
            if (stride <= 0 || (long)count * stride != value.Length - 8)
            {
                throw new InvalidDataException($"Invalid MXF batch dimensions at tag 0x{tag:X4}.");
            }
            return value[8..];
        }

        internal IEnumerable<Guid> References(ushort tag)
        {
            ReadOnlyMemory<byte> refs = Batch(tag, out int stride);
            if (stride != 16)
            {
                throw new InvalidDataException("An MXF strong reference must contain 16 bytes.");
            }
            for (int i = 0; i < refs.Length; i += stride)
            {
                yield return new Guid(refs.Span.Slice(i, stride));
            }
        }
    }
}
