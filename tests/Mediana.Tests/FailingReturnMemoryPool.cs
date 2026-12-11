// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana.Tests
{
    internal class FailingReturnMemoryPool(int failingCapacity) : MemoryPool<byte>
    {
        private bool failed;
        public override int MaxBufferSize => int.MaxValue;

        public override IMemoryOwner<byte> Rent(int minBufferSize = -1) => new TestMemoryOwner(new byte[minBufferSize], () =>
        {
            if (minBufferSize == failingCapacity && !failed)
            {
                failed = true;
                throw new IOException("The test pool rejected a buffer return.");
            }
        });

        protected override void Dispose(bool disposing) { }
    }
}
