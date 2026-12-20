// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Tests
{
    public class AppendableByteSourceTests
    {
        [Fact]
        public async Task SnapshotsHoldTheOpeningExtentAcrossAppendsWithoutBlockingTheLiveCursor()
        {
            MediaBufferAllocator budget = new(32);
            await using AppendableByteSource source = new(budget, 4);
            await using IRandomAccessByteSource empty = source.OpenSnapshot();
            source.Append("abcdef"u8);
            byte[] data = new byte[16];
            Assert.Equal(0, await empty.ReadAsync(data));
            Assert.Equal(6, await source.ReadAsync(data));
            Task<int> live = source.ReadAsync(data).AsTask();
            await using IRandomAccessByteSource prefix = source.OpenSnapshot();
            Assert.Equal(8, budget.AllocatedBytes);
            Assert.Equal(6, prefix.Length);
            Assert.True(prefix.IsPartial);
            byte[] view = new byte[16];
            Assert.Equal(6, await prefix.ReadAtAsync(0, view));
            Assert.Equal("abcdef"u8.ToArray(), view[..6]);
            Assert.False(live.IsCompleted);
            source.Append("ghijkl"u8);
            source.Complete();
            Assert.Equal(6, await live);
            Assert.Equal("ghijkl"u8.ToArray(), data[..6]);
            Assert.Equal(6, await prefix.ReadAsync(view));
            Assert.Equal(0, await prefix.ReadAsync(view));
            Assert.Equal(0, await prefix.ReadAtAsync(long.MaxValue, view));
            Assert.Equal(3, await prefix.ReadAtAsync(3, view));
            Assert.Equal("def"u8.ToArray(), view[..3]);
            await using IRandomAccessByteSource complete = source.OpenSnapshot();
            Assert.False(complete.IsPartial);
            Assert.True(prefix.IsPartial);
            Assert.Equal(12, await complete.ReadAsync(view));
            Assert.Equal(12, source.Position);
            await using ReadAheadByteSource buffered = new(prefix, budget, 4);
            await using RandomAccessCursorByteSource cursor = new(buffered, leaveOpen: true);
            Assert.True(cursor.IsPartial);
            Assert.Equal(2, await cursor.ReadAtAsync(4, view));
            Assert.Equal(0, await cursor.ReadAtAsync(6, view));
        }

        [Fact]
        public async Task SnapshotsRespectCancellationOwnershipAndProducerFailure()
        {
            MediaBufferAllocator budget = new(4);
            await using AppendableByteSource source = new(budget, 4);
            source.Append("abcd"u8);
            await using IRandomAccessByteSource snapshot = source.OpenSnapshot();
            byte[] data = new byte[8];
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await snapshot.ReadAsync(data, new(true)));
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await snapshot.ReadAtAsync(-1, data));
            IOException failure = new("Interrupted download");
            source.Complete(failure);
            Assert.Same(failure, Assert.Throws<IOException>(() => source.OpenSnapshot()));
            Assert.Equal(4, await snapshot.ReadAsync(data));
            Assert.Equal(0, await snapshot.ReadAsync(data));
            await source.DisposeAsync();
            Assert.Equal(0, budget.AllocatedBytes);
            await Assert.ThrowsAsync<ObjectDisposedException>(async () => await snapshot.ReadAtAsync(0, data));
            await snapshot.DisposeAsync();
            await Assert.ThrowsAsync<ObjectDisposedException>(async () => await snapshot.ReadAsync(data));
        }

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
