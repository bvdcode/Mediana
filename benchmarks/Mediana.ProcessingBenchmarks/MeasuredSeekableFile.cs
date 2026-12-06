// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.ProcessingBenchmarks
{
    internal class MeasuredSeekableFile(string path)
        : FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, useAsync: true)
    {
        public long Seeks { get; private set; }

        public override long Seek(long offset, SeekOrigin origin)
        {
            Seeks++;
            return base.Seek(offset, origin);
        }
    }
}
