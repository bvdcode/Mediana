// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Avi
{
    internal readonly record struct AviChunk(uint Id, long Header, uint Length)
    {
        internal const int HeaderBytes = 8;
        public long Data => Header + HeaderBytes;
        public long End => Data + Length;
        public long Next => End + (Length & 1);
    }
}
