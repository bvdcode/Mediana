// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mp4
{
    internal class Mp4LinearPcmCursor(Mp4LinearPcmIndex index) : IMp4SampleCursor
    {
        private int position;
        public bool HasSample => position < index.SampleCount;
        public Mp4SampleLocation Current => index.Locate(position);

        public void Advance(Mp4SampleLocation current) => position++;
    }
}
