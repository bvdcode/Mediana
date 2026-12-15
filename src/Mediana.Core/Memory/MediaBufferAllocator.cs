// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana.Core.Memory
{
    /// <summary>Thread-safe budget for live storage capacity. Object overhead and idle pool storage are not included.</summary>
    public class MediaBufferAllocator
    {
        private long allocatedBytes;
        private readonly MediaBufferAllocator? parent;
        private readonly MemoryPool<byte>? pool;
        private readonly ArrayPool<byte>? arrays;

        public MediaBufferAllocator(long limitBytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitBytes);
            LimitBytes = limitBytes;
        }

        /// <summary>Creates a budget backed by a caller-owned pool. The full capacity of each rental counts against the budget.</summary>
        public MediaBufferAllocator(long limitBytes, MemoryPool<byte> pool) : this(limitBytes)
        {
            ArgumentNullException.ThrowIfNull(pool);
            this.pool = pool;
        }

        /// <summary>Uses a caller-selected array pool across all scopes. The budget counts the full
        /// rented capacity until the final lease ends. Pool retention is controlled by the caller.</summary>
        public static MediaBufferAllocator FromArrayPool(long limitBytes, ArrayPool<byte> pool)
        {
            ArgumentNullException.ThrowIfNull(pool);
            return new(limitBytes, pool);
        }

        private MediaBufferAllocator(long limitBytes, ArrayPool<byte> arrays) : this(limitBytes)
        {
            this.arrays = arrays;
        }

        public long LimitBytes { get; }
        public long AllocatedBytes => Interlocked.Read(ref allocatedBytes);
        internal bool HasExplicitLimit => LimitBytes != long.MaxValue || parent?.HasExplicitLimit == true;

        internal bool CanPreallocate(int length)
        {
            if (arrays is not null || pool is not null && !ReferenceEquals(pool, MemoryPool<byte>.Shared))
            {
                return false;
            }
            // Leave room for the current rental and the next doubling during a resize.
            long capacity = pool is null ? length : System.Numerics.BitOperations.RoundUpToPowerOf2((uint)length);
            for (MediaBufferAllocator? scope = this; scope is not null; scope = scope.parent)
            {
                if (scope.LimitBytes - scope.AllocatedBytes < 3 * capacity)
                {
                    return false;
                }
            }
            return true;
        }

        private MediaBufferAllocator(long limitBytes, MediaBufferAllocator parent) : this(limitBytes)
        {
            this.parent = parent;
            pool = parent.pool;
            arrays = parent.arrays;
        }

        /// <summary>Creates a local budget whose allocations also count against this budget and its ancestors.</summary>
        public MediaBufferAllocator CreateScope(long limitBytes) => new(limitBytes, this);

        /// <summary>Tests whether every allocation from this scope counts against the supplied budget.</summary>
        public bool IsWithin(MediaBufferAllocator budget)
        {
            ArgumentNullException.ThrowIfNull(budget);
            for (MediaBufferAllocator? current = this; current is not null; current = current.parent)
            {
                if (ReferenceEquals(current, budget)) { return true; }
            }
            return false;
        }

        /// <summary>Returns an exclusive zero-initialized buffer of the requested length.</summary>
        public WritableMediaBuffer Allocate(int length) => Allocate(length, clear: true);

        /// <summary>Every byte must be written before publication, including any row and plane padding.</summary>
        internal WritableMediaBuffer AllocateForOverwrite(int length) => Allocate(length, clear: false);

        /// <summary>Short-lived read windows can share storage between refills. Preserve exact-size
        /// allocation for bounded scopes and respect the caller's pool when one was supplied.</summary>
        internal WritableMediaBuffer RentInputWindow(int length)
        {
            if (HasExplicitLimit) { return AllocateForOverwrite(length); }
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
            return AllocatePooled(length, clear: false);
        }

        private WritableMediaBuffer Allocate(int length, bool clear)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
            if (pool is not null || arrays is not null) { return AllocatePooled(length, clear); }
            Reserve(length);
            bool created = false;
            try
            {
                byte[] data = clear ? new byte[length] : GC.AllocateUninitializedArray<byte>(length);
                WritableMediaBuffer buffer = new(new SharedMediaBuffer(data, this));
                created = true;
                return buffer;
            }
            finally
            {
                if (!created) { Release(length); }
            }
        }

        private WritableMediaBuffer AllocatePooled(int length, bool clear)
        {
            Reserve(length);
            int reservedBytes = length;
            IMemoryOwner<byte>? owner = null;
            bool created = false;
            try
            {
                owner = arrays is null ? (pool ?? MemoryPool<byte>.Shared).Rent(length) : new MediaArrayRental(arrays, length);
                Memory<byte> rental = owner.Memory;
                if (rental.Length < length)
                {
                    throw new InvalidOperationException("The pool returned less storage than requested.");
                }
                int additionalBytes = rental.Length - length;
                Reserve(additionalBytes);
                reservedBytes += additionalBytes;
                Memory<byte> data = rental[..length];
                if (clear) { data.Span.Clear(); }
                WritableMediaBuffer buffer = new(new SharedMediaBuffer(data, this, owner));
                created = true;
                return buffer;
            }
            finally
            {
                if (!created)
                {
                    try { owner?.Dispose(); }
                    finally { Release(reservedBytes); }
                }
            }
        }

        internal void Reserve(int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            while (true)
            {
                long current = AllocatedBytes;
                if (length > LimitBytes - current)
                {
                    throw new MediaMemoryLimitException(length, LimitBytes);
                }
                if (Interlocked.CompareExchange(ref allocatedBytes, current + length, current) == current)
                {
                    break;
                }
            }
            bool reserved = false;
            try
            {
                parent?.Reserve(length);
                reserved = true;
            }
            finally
            {
                if (!reserved) { Interlocked.Add(ref allocatedBytes, -length); }
            }
        }

        internal void Release(int length)
        {
            Interlocked.Add(ref allocatedBytes, -length);
            parent?.Release(length);
        }
    }
}
