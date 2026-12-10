// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    /// <summary>The native track declaration for codec or registered BlockAdditional data.</summary>
    public readonly record struct MatroskaBlockAdditionMapping(ulong? Id, ulong Type, string? Name, ReadOnlyMemory<byte>? ExtraData);
}
