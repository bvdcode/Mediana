// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Core.Memory;

namespace Mediana.Cli
{
    internal static class CommandMediaResources
    {
        internal static MediaOpenOptions OpenOptions { get; } = new();

        internal static MediaBufferAllocator CreateAllocator() => new(long.MaxValue, MemoryPool<byte>.Shared);
    }
}
