// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads forward-only H.262 elementary video as untimed byte fragments.</summary>
    public class Mpeg2ElementaryReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "mpeg2video.managed";
        public int ProbeLength => 256;

        public bool CanRead(ReadOnlySpan<byte> prefix) => MpegVideoSequence.HasElementarySequence(prefix);

        public ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) =>
            MpegVideoElementaryReader.OpenAsync(source, allocator, ProbeLength, CanRead, mpeg2: true, cancellationToken);
    }
}
