// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Containers.Mxf
{
    internal class MxfElementIndex(MediaBufferAllocator allocator) : PagedIndex<MxfExtent>(allocator)
    {
        internal bool ProbeAvc { get; set; }
    }
}
