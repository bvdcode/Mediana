// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Core.Memory
{
    /// <summary>Exclusive writable storage. Publish invalidates this owner and all borrowed writable views.</summary>
    public class WritableMediaBuffer : IDisposable
    {
        private SharedMediaBuffer? storage;

        internal WritableMediaBuffer(SharedMediaBuffer storage) => this.storage = storage;

        public Memory<byte> Memory => GetStorage().Data;

        /// <summary>Returns a writable view borrowed until publication or disposal.</summary>
        public Span<byte> Span => GetStorage().Data.Span;

        /// <summary>Transfers ownership to a read-only lease without copying. This owner is not thread-safe.</summary>
        public MediaBuffer Publish()
        {
            SharedMediaBuffer current = GetStorage();
            MediaBuffer result = new(current);
            storage = null;
            return result;
        }

        /// <summary>Transfers a written prefix and keeps the full capacity charged to the budget.</summary>
        internal MediaBuffer Publish(int length)
        {
            MediaBuffer result = new(GetStorage(), length);
            storage = null;
            return result;
        }

        public void Dispose() => Interlocked.Exchange(ref storage, null)?.Release();

        private SharedMediaBuffer GetStorage() =>
            storage ?? throw new ObjectDisposedException(nameof(WritableMediaBuffer));
    }
}
