// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core
{
    public static class MediaValidationModeExtensions
    {
        /// <summary>Returns whether the caller permits recovery of interpretable input.</summary>
        public static bool AllowsRecovery(this MediaValidationMode mode) => mode switch
        {
            MediaValidationMode.Compatible => true,
            MediaValidationMode.Strict => false,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
    }
}
