// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Ivf
{
    /// <summary>Reads version-zero IVF video from the start of a sequential byte source.</summary>
    public class IvfReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "ivf.managed";
        public int ProbeLength => 4;

        public bool CanRead(ReadOnlySpan<byte> prefix) => prefix.StartsWith("DKIF"u8);

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            byte[] bytes = new byte[IvfHeader.Size];
            await source.ReadExactlyAsync(bytes, cancellationToken).ConfigureAwait(false);
            return new IvfReader(source, allocator, IvfHeader.Read(bytes), bytes);
        }
    }
}
