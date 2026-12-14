// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads MPEG-1 elementary video as forward-only byte fragments.</summary>
    public class Mpeg1ElementaryReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "mpeg1video.managed";
        public int ProbeLength => 256;

        public bool CanRead(ReadOnlySpan<byte> prefix) => MpegVideoSequence.HasMpeg1ElementarySequence(prefix);

        public ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) =>
            MpegVideoElementaryReader.OpenAsync(source, allocator, ProbeLength, CanRead, mpeg2: false, cancellationToken);
    }
}
