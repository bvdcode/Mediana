// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs
{
    /// <summary>Optional live rate control. Use between codec calls on the encoder's thread.</summary>
    public interface IEncoderBitRateControl
    {
        /// <summary>Target bits per second, or null when the current configuration has no bit rate target.</summary>
        int? TargetBitRate { get; }

        /// <summary>Changes the target for subsequent input without changing the stream declaration.
        /// Reset restores the initial target.</summary>
        void SetTargetBitRate(int bitsPerSecond);
    }
}
