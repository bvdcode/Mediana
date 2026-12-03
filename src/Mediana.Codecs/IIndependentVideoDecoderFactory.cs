// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs
{
    /// <summary>Supports independent progressive frame decoding with one frame per access unit
    /// when the container declares stable configuration and the opening packet passes restart inspection.</summary>
    internal interface IIndependentVideoDecoderFactory : IRandomAccessDecoderFactory
    {
        IRandomAccessInspector? CreateIndependentGroupInspector(EncodedStreamInfo stream);
    }
}
