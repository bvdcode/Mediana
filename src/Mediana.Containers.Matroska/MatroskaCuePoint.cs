// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaCuePoint(ulong Time, ulong Track, long Offset, ulong? RelativePosition);
}
