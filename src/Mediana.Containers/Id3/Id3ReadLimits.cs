// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Id3
{
    internal readonly record struct Id3ReadLimits(long MaximumBytes, int MaximumFrames, int MaximumTextBytes, int MaximumPictures);
}
