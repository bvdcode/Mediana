// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaIndexedBlock(long PayloadOffset, long EndOffset,
        int ClusterIndex, int StreamIndex, int ExtensionsIndex, int FirstBoundary, short RelativeTimestamp,
        ushort FrameCount, byte Flags, bool IsSimpleBlock, bool HasReferences);
}
