// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.IO
{
    /// <summary>Supports reads relative to the source origin without changing the sequential read position.
    /// Reads and disposal must not overlap. A zero read for a nonempty destination means EOF.</summary>
    public interface IRandomAccessByteSource : IByteSource
    {
        /// <summary>True for a fixed view ending at a download boundary. Its last container packet or
        /// codec unit may still be incomplete. Ordinary files and complete views return false.</summary>
        bool IsPartial => false;

        internal int ReadAheadBytes => 0;

        internal ValueTask ReadSparseRangeAsync(long offset, Memory<byte> destination, CancellationToken token) =>
            this.ReadRequiredAtAsync(offset, destination, token);

        ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default);
    }
}
