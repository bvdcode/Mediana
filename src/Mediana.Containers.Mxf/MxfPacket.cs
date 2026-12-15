// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mxf
{
    internal readonly record struct MxfPacket(long Offset, int Length, long Presentation, int Duration,
        bool Key, bool SequenceHeaderHint = false);
}
