// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Runtime.ExceptionServices;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.IO
{
    /// <summary>Retains appended bytes for sequential reads and replay from any offset.
    /// One reader may run concurrently with a producer. A read past the buffered prefix
    /// waits for the requested offset, completion, cancellation or disposal.</summary>
    public class AppendableByteSource : IRandomAccessByteSource
    {
        private const int DefaultBlockSize = 64 * 1024;
        private readonly Lock gate = new();
        private readonly MediaBufferAllocator allocator;
        private readonly int blockSize;
        private readonly List<WritableMediaBuffer> blocks = [];
        private long buffered;
        private long position;
        private long waitingOffset;
        private TaskCompletionSource? pending;
        private ExceptionDispatchInfo? failure;
        private bool completed;
        private bool disposed;

        public AppendableByteSource() : this(new MediaBufferAllocator(long.MaxValue, MemoryPool<byte>.Shared)) { }

        /// <summary>The caller's budget is charged for the capacity of each retained block until disposal.</summary>
        public AppendableByteSource(MediaBufferAllocator allocator, int blockSize = DefaultBlockSize)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockSize);
            this.allocator = allocator;
            this.blockSize = blockSize;
        }

        /// <summary>The final length is known only after successful completion.</summary>
        public long? Length
        {
            get { lock (gate) { return completed && failure is null ? buffered : null; } }
        }

        /// <summary>Number of bytes supplied by successful appends, including previously read bytes.</summary>
        public long BufferedLength
        {
            get { lock (gate) { return buffered; } }
        }

        public long Position
        {
            get { lock (gate) { return position; } }
        }

        /// <summary>Borrow the bytes available now without copying them or moving the read cursor.
        /// The view has a fixed length and independent reads, even while the original reader waits.
        /// Keep this source alive until all views are disposed. Reopen to include later appends.</summary>
        public IRandomAccessByteSource OpenSnapshot()
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                failure?.Throw();
                return new BufferedSnapshot(this, buffered, !completed);
            }
        }

        internal int ReadSnapshot(long offset, Span<byte> destination)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return Copy(offset, destination, advance: false);
            }
        }

        /// <summary>Copies a chunk into retained storage. A failed reservation leaves the prefix unchanged.</summary>
        public void Append(ReadOnlySpan<byte> data)
        {
            lock (gate)
            {
                RequireProducer();
                if (data.IsEmpty) { return; }
                long end = checked(buffered + data.Length);
                if (end > (long)blocks.Count * blockSize)
                {
                    Reserve(checked((int)((end - 1) / blockSize + 1)));
                }
                long offset = buffered;
                while (!data.IsEmpty)
                {
                    Span<byte> destination = BlockTail(offset);
                    int count = Math.Min(data.Length, destination.Length);
                    data[..count].CopyTo(destination);
                    data = data[count..];
                    offset += count;
                }
                buffered = end;
                if (pending is not null && waitingOffset < buffered) { pending.TrySetResult(); }
            }
        }

        /// <summary>Stops appends. Readers can drain the prefix before seeing EOF or the supplied exception.</summary>
        public void Complete(Exception? error = null)
        {
            lock (gate)
            {
                RequireProducer();
                failure = error is null ? null : ExceptionDispatchInfo.Capture(error);
                completed = true;
                pending?.TrySetResult();
            }
        }

        /// <summary>Returns the sequential cursor to the first byte without affecting the producer.</summary>
        public void Rewind()
        {
            lock (gate)
            {
                RequireReader();
                position = 0;
            }
        }

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default) =>
            ReadCore(null, destination, cancellationToken);

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            return ReadCore(offset, destination, cancellationToken);
        }

        private ValueTask<int> ReadCore(long? offset, Memory<byte> destination, CancellationToken token)
        {
            lock (gate)
            {
                RequireReader();
                token.ThrowIfCancellationRequested();
                long start = offset ?? position;
                if (destination.IsEmpty) { return ValueTask.FromResult(0); }
                if (start < buffered || completed)
                {
                    return ValueTask.FromResult(Copy(start, destination.Span, !offset.HasValue));
                }
                waitingOffset = start;
                pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
                return WaitForDataAsync(pending.Task, destination, !offset.HasValue, token);
            }
        }

        private async ValueTask<int> WaitForDataAsync(Task ready, Memory<byte> destination, bool advance,
            CancellationToken token)
        {
            try
            {
                await ready.WaitAsync(token).ConfigureAwait(false);
                lock (gate)
                {
                    ObjectDisposedException.ThrowIf(disposed, this);
                    token.ThrowIfCancellationRequested();
                    return Copy(waitingOffset, destination.Span, advance);
                }
            }
            finally
            {
                lock (gate) { pending = null; }
            }
        }

        private int Copy(long offset, Span<byte> destination, bool advance)
        {
            if (offset >= buffered)
            {
                failure?.Throw();
                return 0;
            }
            int length = (int)Math.Min(destination.Length, buffered - offset);
            int copied = 0;
            while (copied < length)
            {
                ReadOnlySpan<byte> source = BlockTail(offset + copied);
                int count = Math.Min(source.Length, length - copied);
                source[..count].CopyTo(destination[copied..]);
                copied += count;
            }
            if (advance) { position += length; }
            return length;
        }

        private Span<byte> BlockTail(long offset)
        {
            (long index, long within) = Math.DivRem(offset, blockSize);
            return blocks[(int)index].Span[(int)within..];
        }

        private void Reserve(int required)
        {
            int original = blocks.Count;
            try
            {
                while (blocks.Count < required)
                {
                    blocks.EnsureCapacity(blocks.Count + 1);
                    blocks.Add(allocator.AllocateForOverwrite(blockSize));
                }
            }
            finally
            {
                if (blocks.Count < required)
                {
                    try { MediaResourceCleanup.DisposeAll(blocks.Skip(original)); }
                    finally { blocks.RemoveRange(original, blocks.Count - original); }
                }
            }
        }

        private void RequireProducer()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed) { throw new InvalidOperationException("The source has already completed."); }
        }

        private void RequireReader()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (pending is not null) { throw new InvalidOperationException("A read is already pending."); }
        }

        public ValueTask DisposeAsync()
        {
            lock (gate)
            {
                if (disposed) { return ValueTask.CompletedTask; }
                disposed = true;
                pending?.TrySetResult();
            }
            try { MediaResourceCleanup.DisposeAll(blocks); }
            finally { blocks.Clear(); }
            GC.SuppressFinalize(this);
            return ValueTask.CompletedTask;
        }
    }
}
