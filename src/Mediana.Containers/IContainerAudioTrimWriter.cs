// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    /// <summary>Receives counts of decoded samples to trim at the track boundaries before finalization.</summary>
    public interface IContainerAudioTrimWriter
    {
        void SetAudioTrim(int streamIndex, int primingSamples, int paddingSamples);
    }
}
