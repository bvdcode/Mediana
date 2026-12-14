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

        public MediaBufferAllocator(long limitBytes)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limitBytes);
            LimitBytes = limitBytes;
        }

        /// <summary>Creates a budget backed by a caller-owned pool. Rentals are cleared and their complete capacity counts against the budget.</summary>
        public MediaBufferAllocator(long limitBytes, MemoryPool<byte> pool) : this(limitBytes)
        {
            ArgumentNullException.ThrowIfNull(pool);
            this.pool = pool;
        }

        public long LimitBytes { get; }
        public long AllocatedBytes => Interlocked.Read(ref allocatedBytes);
        internal bool HasExplicitLimit => LimitBytes != long.MaxValue || parent?.HasExplicitLimit == true;

        internal bool CanPreallocate(int length)
        {
            if (pool is not null && !ReferenceEquals(pool, MemoryPool<byte>.Shared))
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

        public WritableMediaBuffer Allocate(int length)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
            if (pool is not null) { return AllocatePooled(length); }
            Reserve(length);
            bool created = false;
            try
            {
                WritableMediaBuffer buffer = new(new SharedMediaBuffer(new byte[length], this));
                created = true;
                return buffer;
            }
            finally
            {
                if (!created) { Release(length); }
            }
        }

        private WritableMediaBuffer AllocatePooled(int length)
        {
            Reserve(length);
            int reservedBytes = length;
            IMemoryOwner<byte>? owner = null;
            bool created = false;
            try
            {
                owner = pool!.Rent(length);
                Memory<byte> rental = owner.Memory;
                if (rental.Length < length)
                {
                    throw new InvalidOperationException("The pool returned less storage than requested.");
                }
                int additionalBytes = rental.Length - length;
                Reserve(additionalBytes);
                reservedBytes += additionalBytes;
                Memory<byte> data = rental[..length];
                data.Span.Clear();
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

        private void Reserve(int length)
        {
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
