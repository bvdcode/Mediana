// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Av1
{
    /// <summary>Reads sized AV1 OBUs grouped by temporal delimiters from a forward-only byte source.</summary>
    public class Av1ObuReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "av1.obu.managed";
        public int ProbeLength => 1024;

        public bool CanRead(ReadOnlySpan<byte> prefix) => Av1ObuFraming.HasOpeningSequence(prefix);

        public ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            return new Av1ObuStreamReader(source, allocator).OpenAsync(cancellationToken);
        }
    }
}
