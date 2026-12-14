// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Streaming.Http
{
    /// <summary>Settings for multipart Motion JPEG input. The HTTP client remains caller-owned.</summary>
    public record MjpegHttpOptions
    {
        public HttpClient? Client { get; init; }
        public MediaValidationMode ValidationMode { get; init; } = MediaValidationMode.Compatible;
        public Action<string>? WarningHandler { get; init; }
        public int MaxHeaderBytes { get; init; } = Array.MaxLength;
        public int MaxFrameBytes { get; init; } = Array.MaxLength;

        /// <summary>Optional wall time allowed for connection headers or one complete picture, including skipped parts.</summary>
        public TimeSpan StallTimeout { get; init; } = Timeout.InfiniteTimeSpan;

        /// <summary>Specify a cadence for recorded streams. By default timestamps follow the monotonic clock of frame arrival.</summary>
        public FrameRate? FrameRate { get; init; }

        internal TimeBase Validate()
        {
            _ = ValidationMode.AllowsRecovery();
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxHeaderBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxFrameBytes);
            if (StallTimeout != Timeout.InfiniteTimeSpan &&
                (StallTimeout <= TimeSpan.Zero || StallTimeout.TotalMilliseconds > uint.MaxValue - 1))
            {
                throw new ArgumentOutOfRangeException(nameof(StallTimeout));
            }
            if (FrameRate is not FrameRate rate) { return TimeBase.TimeSpanTicks; }
            rate.Validate();
            return new(checked((int)rate.Denominator), checked((int)rate.Numerator));
        }
    }
}
