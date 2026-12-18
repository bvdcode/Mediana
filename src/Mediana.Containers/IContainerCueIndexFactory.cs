// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers
{
    /// <summary>Optional sparse video index. Null stream index selects the first video track in container order.</summary>
    public interface IContainerCueIndexFactory : IContainerReaderFactory
    {
        ValueTask<IContainerCueIndex> OpenCueIndexAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            int? videoStreamIndex = null, CancellationToken cancellationToken = default);
    }
}
