// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Documents.CompoundOffice
{
    internal readonly record struct PublisherBlock(byte Id, byte Type, ReadOnlyMemory<byte> Data)
    {
        internal int Number => Data.Length switch
        {
            0 => 0,
            2 => BinaryPrimitives.ReadUInt16LittleEndian(Data.Span),
            4 => BinaryPrimitives.ReadInt32LittleEndian(Data.Span),
            _ => throw new InvalidDataException("Invalid Publisher numeric field.")
        };
    }
}
