// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    internal readonly record struct MatroskaMuxFrame(int Track, long Timestamp, long Duration, long EndNanoseconds,
        bool KeyFrame, bool Invisible = false, long DiscardPadding = 0, int AlphaIndex = -1);
}
