// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Codecs
{
    /// <summary>Each input packet is a complete picture. Omitting arbitrary packets before decoding
    /// cannot affect the reconstruction or timing of any later picture.</summary>
    public interface IIntraFrameVideoDecoder : IMediaCodec<MediaPacket, VideoFrame>
    {
    }
}
