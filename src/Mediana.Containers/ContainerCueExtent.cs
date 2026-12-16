// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>Interleaved source bytes covered by a cue interval. WindowBytes spans the full
    /// read window including preroll. MediaBytes estimates the part belonging to the interval,
    /// including container overhead and other tracks. Neither value is a packet count or a TS size.</summary>
    public readonly record struct ContainerCueExtent(long WindowBytes, long MediaBytes);
}
