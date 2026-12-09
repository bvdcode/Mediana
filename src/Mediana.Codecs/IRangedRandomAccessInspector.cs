// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs
{
    /// <summary>Inspects independent access headers without requiring the complete packet payload.</summary>
    public interface IRangedRandomAccessInspector : IRandomAccessInspector
    {
        /// <summary>The callback reads an exact subrange of the indexed packet. An independent result validates
        /// restart syntax against the opening configuration, without validating coded sample data.</summary>
        ValueTask<RandomAccessInspection> InspectAsync(int packetSize,
            Func<int, Memory<byte>, CancellationToken, ValueTask> readExactly,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default);
    }
}
