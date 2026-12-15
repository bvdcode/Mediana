// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Video payload budget and suggested source cadence for one transport.</summary>
    public readonly record struct RtpVideoTarget(int BitRate, FrameRate FrameRate)
    {
        /// <summary>Reserve capacity for audio, packet headers, repair and other traffic. Reduce
        /// cadence as necessary to retain the requested mean bits per picture. Returns false if
        /// even the minimum cadence would exceed the remaining budget.</summary>
        public static bool TryAllocate(int transportBitRate, int reservedBitRate, int minimumBitsPerPicture,
            FrameRate minimumFrameRate, FrameRate maximumFrameRate, out RtpVideoTarget target)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(transportBitRate);
            ArgumentOutOfRangeException.ThrowIfNegative(reservedBitRate);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(minimumBitsPerPicture);
            minimumFrameRate.Validate();
            maximumFrameRate.Validate();
            if (Less(maximumFrameRate, minimumFrameRate))
            {
                throw new ArgumentOutOfRangeException(nameof(maximumFrameRate));
            }

            target = default;
            int available = transportBitRate - reservedBitRate;
            if (available <= 0)
            {
                return false;
            }
            FrameRate cadence = new(available, minimumBitsPerPicture);
            if (Less(cadence, minimumFrameRate))
            {
                return false;
            }
            target = new(available, Less(cadence, maximumFrameRate) ? cadence : maximumFrameRate);
            return true;
        }

        private static bool Less(FrameRate left, FrameRate right) =>
            (BigInteger)left.Numerator * (BigInteger)right.Denominator <
            (BigInteger)right.Numerator * (BigInteger)left.Denominator;
    }
}
