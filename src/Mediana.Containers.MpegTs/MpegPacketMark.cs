// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    internal readonly record struct MpegPacketMark(long Offset, MediaTimestamp? PresentationTime, MediaTimestamp? DecodeTime);
}
