// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    /// <summary>Per-track decisions after successful output. Null indicates an absent track.</summary>
    public record MediaConversionResult(bool? CopiedVideo, bool? CopiedAudio);
}
