// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mxf
{
    internal readonly struct MxfExtent(long offset, long length)
    {
        internal long Offset { get; } = offset;
        internal long Length => length >= 0 ? length : throw new InvalidOperationException("Unresolved MXF element.");
        internal bool IncludesKey => length < 0;
        internal long Limit => IncludesKey ? -length : Offset + length;

        // Store the exclusive bound instead of a payload size until the KLV header is read.
        internal static MxfExtent Indexed(long key, long limit)
        {
            if (limit - key < MxfKlvHeader.MinimumHeaderBytes)
            {
                throw new InvalidDataException("Truncated indexed MXF KLV header.");
            }
            return new(key, -limit);
        }
    }
}
