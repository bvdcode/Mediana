// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Containers.Avi
{
    internal class AviPacketIndex(MediaBufferAllocator allocator) : PagedIndex<AviPacketEntry>(allocator)
    {
        public void ExtendLastDuration(long duration)
        {
            AviPacketEntry entry = this[Count - 1];
            entry = entry with { Duration = checked(entry.Duration + duration) };
            Replace(Count - 1, entry);
        }
    }
}
