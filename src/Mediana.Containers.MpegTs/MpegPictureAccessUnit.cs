// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;

namespace Mediana.Containers.MpegTs
{
    internal readonly record struct MpegPictureAccessUnit(long Start, long End, MpegPacketMark Mark, TimeBase FieldClock,
        int CodingType, int TemporalReference, bool HasSequence, int PictureStructure = 3, int Fields = 2);
}
