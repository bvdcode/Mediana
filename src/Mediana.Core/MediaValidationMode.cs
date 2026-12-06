// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core
{
    /// <summary>Controls whether a reader may recover from deviations it can interpret unambiguously.</summary>
    public enum MediaValidationMode
    {
        /// <summary>Permit supported recoveries and report them through the reader's diagnostics.</summary>
        Compatible,

        /// <summary>Reject deviations covered by the reader's compatibility policy.</summary>
        Strict
    }
}
