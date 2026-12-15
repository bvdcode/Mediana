// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    /// <summary>Writes VP8, VP9, AV1, Opus and Vorbis in WebM. Seekable destinations get an index.
    /// Forward-only destinations get an open-ended segment. Supply interleaved packets in timestamp order.</summary>
    public class WebmWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.webm.writer";
        public string FormatId => "webm";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator) =>
            MatroskaWriterFactory.CreateWriter(destination, streams, allocator, webm: true);
    }
}
