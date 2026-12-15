// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;

namespace Mediana
{
    internal interface IPlaybackAudio : IPlaybackTrack
    {
        EncodedStreamInfo? RightStream { get; }
        AudioFrame Take(CancellationToken token);
    }
}
