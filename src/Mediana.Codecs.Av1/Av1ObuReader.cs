// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal ref struct Av1ObuReader(ReadOnlySpan<byte> encoded, bool allowImplicitFinalSize = true)
    {
        private Formats.Video.Av1ObuReader reader = new(encoded, allowImplicitFinalSize);

        internal readonly int ByteOffset => reader.ByteOffset;
        internal readonly Av1ObuLayer Layer => new(reader.HasExtension, reader.TemporalId, reader.SpatialId);

        internal bool TryRead(out int type, out ReadOnlySpan<byte> payload) => reader.TryRead(out type, out payload);
    }
}
