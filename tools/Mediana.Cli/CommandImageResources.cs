// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Cli
{
    internal static class CommandImageResources
    {
        internal static ImageOpenOptions OpenOptions { get; } = new();
        internal static VisualExportOptions ExportOptions { get; } = new();
        internal static MediaOpenOptions ProbeOptions => CommandMediaResources.OpenOptions;
        internal static MediaBufferAllocator CreateAllocator() => CommandMediaResources.CreateAllocator();
    }
}
