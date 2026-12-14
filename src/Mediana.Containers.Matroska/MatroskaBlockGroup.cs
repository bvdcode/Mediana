// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaBlockGroup(EbmlElement Block, MatroskaBlockHeader Header,
        bool HasReferences, MatroskaBlockExtensions Extensions);
}
