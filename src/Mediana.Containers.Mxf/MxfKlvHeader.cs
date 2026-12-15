// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mxf
{
    internal readonly record struct MxfKlvHeader(ulong Registry, uint Category, uint Item, long Offset, ulong Size);
}
