// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Codecs.Mpeg2
{
    internal record Mpeg2PendingField(Mpeg2PictureHeader Picture, WritableMediaBuffer Surface, MediaTimestamp? Timestamp);
}
