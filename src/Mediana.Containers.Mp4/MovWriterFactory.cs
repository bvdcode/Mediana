// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Containers.Mp4
{
    /// <summary>Writes indexed QuickTime MOV, including ProRes 422 Standard video.</summary>
    public class MovWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.mov.writer";
        public string FormatId => "mov";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
            => Mp4WriterFactory.CreateClassic(destination, streams, allocator, quickTime: true);
    }
}
