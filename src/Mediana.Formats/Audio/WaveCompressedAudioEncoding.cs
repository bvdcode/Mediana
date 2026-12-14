// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Audio
{
    public enum WaveCompressedAudioEncoding
    {
        MicrosoftAdpcm = 0x0002,
        ALaw = 0x0006,
        MuLaw = 0x0007,
        ImaAdpcm = 0x0011,
        G726 = 0x0045,
        G722 = 0x028f
    }
}
