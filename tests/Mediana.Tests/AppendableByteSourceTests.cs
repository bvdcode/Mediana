// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Tests
{
    public class AppendableByteSourceTests
    {
        [Fact]
        public async Task SplitWritesAndIndependentRangesReadAcrossBlocksBeforeAndAfterCompletion()
        {
            MediaBufferAllocator budget = new(15);
            await using AppendableByteSource source = new(budget, blockSize: 5);
            byte[] bytes = new byte[20];
            Task<int> first = source.ReadAsync(bytes).AsTask();
            source.Append([]);
            Assert.False(first.IsCompleted);
            source.Append("ab"u8);
            Assert.Equal(2, await first);
            Assert.Equal(2, source.Position);
            Assert.Null(source.Length);
            Task<int> range = source.ReadAtAsync(4, bytes).AsTask();
            source.Append("cd"u8);
            Assert.False(range.IsCompleted);
            Assert.Throws<InvalidOperationException>(source.Rewind);
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await source.ReadAsync(bytes));
            source.Append("efghijkl"u8);
            Assert.Equal(8, await range);
            Assert.Equal("efghijkl"u8.ToArray(), bytes[..8]);
            Assert.Equal(2, source.Position);
            Assert.Equal(12, source.BufferedLength);
            Assert.Equal(15, budget.AllocatedBytes);
            Assert.Equal(10, await source.ReadAsync(bytes));
            Assert.Equal("cdefghijkl"u8.ToArray(), bytes[..10]);
            source.Rewind();
            Assert.Equal(12, await source.ReadAsync(bytes));
            Assert.Equal("abcdefghijkl"u8.ToArray(), bytes[..12]);
            Task<int> end = source.ReadAsync(bytes).AsTask();
            Assert.False(end.IsCompleted);
            source.Complete();
            Assert.Equal(0, await end);
            Assert.Equal(12, source.Length);
            Assert.Equal(0, await source.ReadAtAsync(100, bytes));
            Assert.Throws<InvalidOperationException>(() => source.Append("m"u8));
            Assert.Throws<InvalidOperationException>(() => source.Complete());
            source.Rewind();
            Assert.Equal(12, await source.ReadAsync(bytes));
            await source.DisposeAsync();
            Assert.Equal(0, budget.AllocatedBytes);
        }

        [Fact]
        public async Task ReadsExposeOnlyTheWrittenPrefixOfPooledBlocks()
        {
            using CountingMemoryPool pool = new(0xff);
            MediaBufferAllocator budget = new(32, pool);
            await using AppendableByteSource source = new(budget, blockSize: 5);
            source.Append("1234"u8);
            source.Append("567"u8);
            byte[] destination = new byte[9];
            Assert.Equal(7, await source.ReadAsync(destination));
            Assert.Equal("1234567"u8.ToArray(), destination[..7]);
            Assert.Equal(new byte[2], destination[7..]);
            source.Complete();
            Array.Clear(destination);
            Assert.Equal(3, await source.ReadAtAsync(4, destination));
            Assert.Equal("567"u8.ToArray(), destination[..3]);
            Assert.Equal(new byte[6], destination[3..]);
            Assert.Equal(0, await source.ReadAtAsync(7, destination));
        }

        [Fact]
        public async Task FailedMultiBlockAppendRollsBackAndDoesNotWakeTheReader()
        {
            using CountingMemoryPool pool = new(0xff);
            MediaBufferAllocator budget = new(32, pool);
            await using AppendableByteSource source = new(budget, blockSize: 16);
            source.Append([11, 22]);
            byte[] bytes = new byte[3];
            Task<int> wait = source.ReadAtAsync(2, bytes).AsTask();
            Assert.Throws<MediaMemoryLimitException>(() => source.Append(new byte[31]));
            Assert.False(wait.IsCompleted);
            Assert.Equal(16, budget.AllocatedBytes);
            Assert.Equal(2, source.BufferedLength);
            source.Append([33]);
            Assert.Equal(1, await wait);
            Assert.Equal(3, await source.ReadAsync(bytes));
            Assert.Equal(new byte[] { 11, 22, 33 }, bytes);
            await source.DisposeAsync();
            Assert.Equal(0, budget.AllocatedBytes);
            Assert.Equal(pool.Rentals, pool.Returns);
        }

        [Fact]
        public async Task CancellationKeepsTheCursorAndProducerErrorsAreDistinctFromEof()
        {
            await using AppendableByteSource source = new();
            using CancellationTokenSource stop = new();
            byte[] bytes = new byte[3];
            Assert.Equal(0, await source.ReadAsync(Memory<byte>.Empty));
            Task<int> wait = source.ReadAsync(bytes, stop.Token).AsTask();
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
            Assert.Equal(0, source.Position);
            source.Append([42]);
            IOException failure = new("Producer failed.");
            Task<int> next = source.ReadAtAsync(1, bytes).AsTask();
            source.Complete(failure);
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(() => next));
            Assert.Null(source.Length);
            Assert.Equal(1, await source.ReadAsync(bytes));
            Assert.Equal(42, bytes[0]);
            Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await source.ReadAsync(bytes)));
        }

        [Fact]
        public async Task DisposalWakesAPendingReaderAndRejectsSubsequentOperations()
        {
            AppendableByteSource source = new();
            source.Append([1]);
            Task<int> wait = source.ReadAtAsync(4, new byte[1]).AsTask();
            await source.DisposeAsync();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => wait);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () => await source.ReadAsync(new byte[1]));
            Assert.Throws<ObjectDisposedException>(() => source.Append([2]));
            await source.DisposeAsync();
        }
    }
}
