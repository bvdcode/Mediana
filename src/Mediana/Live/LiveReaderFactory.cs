// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Memory;

namespace Mediana
{
    /// <summary>Opens a fresh reader per connection attempt. The live client owns each returned reader.</summary>
    public delegate ValueTask<IContainerReader> LiveReaderFactory(MediaBufferAllocator allocator, CancellationToken cancellationToken);
}
