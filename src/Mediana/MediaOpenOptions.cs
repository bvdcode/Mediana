// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana
{
    public record MediaOpenOptions
    {
        public long BufferBudgetBytes { get; init; } = long.MaxValue;
        /// <summary>Maximum complete encoded input retained when inspecting an image or document.</summary>
        public int MaxImageInputBytes { get; init; } = Array.MaxLength;
        public int MaxProbeBytes { get; init; } = int.MaxValue;
        /// <summary>Optional total container read budget, including skipped packets and EOF checks.</summary>
        public long? MaxPacketReads { get; init; }
        /// <summary>Optional total session read budget, including timestamp selection and EOF checks.</summary>
        public long? MaxFrameReads { get; init; }

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(BufferBudgetBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxProbeBytes);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxImageInputBytes);
            if (MaxPacketReads is long packets)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(packets);
            }
            if (MaxFrameReads is long frames)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);
            }
        }
    }
}
