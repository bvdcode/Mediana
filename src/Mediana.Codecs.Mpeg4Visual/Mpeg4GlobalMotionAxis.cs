// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Mpeg4Visual
{
    internal readonly record struct Mpeg4GlobalMotionAxis(long LumaOrigin, long ChromaOrigin, long AlongX, long AlongY);
}
