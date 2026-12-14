// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana.Core.Memory
{
    internal class MediaArrayRental(ArrayPool<byte> pool, int length) : IMemoryOwner<byte>
    {
        private byte[]? data = pool.Rent(length);

        public Memory<byte> Memory => data ?? throw new ObjectDisposedException(nameof(MediaArrayRental));

        public void Dispose()
        {
            if (Interlocked.Exchange(ref data, null) is byte[] rental) { pool.Return(rental); }
            GC.SuppressFinalize(this);
        }
    }
}
