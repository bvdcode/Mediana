// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers
{
    public interface IContainerReaderFactory
    {
        string ImplementationId { get; }
        int ProbeLength { get; }
        bool CanRead(ReadOnlySpan<byte> prefix);

        /// <summary>Suggested capacity of the first forward-only read. Opening can reuse bytes beyond
        /// the signature without waiting for them. All registered readers must allow read-ahead.</summary>
        int PreferredSequentialReadSize => ProbeLength;

        /// <summary>Indicates that the reader accepts a leading ID3v2 tag. Recognition can inspect
        /// the signature after the tag; opening still receives the complete input.</summary>
        bool SupportsLeadingId3v2 => false;

        /// <summary>Borrows the source for the reader lifetime. Failure must release all internal resources.</summary>
        ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default);

        /// <summary>Opens for a single-stream operation. Implementations may leave other codec configurations
        /// opaque while preserving original stream indices. The caller still selects the requested stream.</summary>
        ValueTask<IContainerReader> OpenSelectedAsync(IByteSource source, MediaBufferAllocator allocator,
            ContainerStreamSelection selection, CancellationToken cancellationToken = default) =>
            OpenAsync(source, allocator, cancellationToken);
    }
}
