// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Mp4
{
    internal class Mp4TrackCursor(Mp4SampleTable table) : IMp4SampleCursor
    {
        private Mp4TrackPosition position = new(table);

        public bool HasSample => position.HasSample;
        public Mp4SampleLocation Current => position.Current;
        public void Advance(Mp4SampleLocation current) => position.Advance(current);

        public void Seek(int index, CancellationToken token) => position = new(table, index, token);
    }
}
