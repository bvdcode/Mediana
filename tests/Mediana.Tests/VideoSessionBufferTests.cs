// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class VideoSessionBufferTests
    {
        [Fact]
        public async Task ReleasedVideoStorageIsClearedAndReusedOnlyAfterTheFinalLease()
        {
            FixtureDecoderFactory decoder = new();
            await using ShortReadSource source = new([.. "TEST"u8, 11]);
            await using VideoSession session = await Engine(decoder).OpenVideoAsync(source, new MediaOpenOptions { BufferBudgetBytes = 1024 });
            MediaBufferAllocator allocator = Assert.IsType<MediaBufferAllocator>(decoder.Allocator);
            long baseline = allocator.AllocatedBytes;
            using WritableMediaBuffer original = allocator.Allocate(257);
            byte[] first = Storage(original);
            original.Span.Fill(29);
            using MediaBuffer published = original.Publish();
            using MediaBuffer view = published.Slice(1, 1);
            published.Dispose();
            using WritableMediaBuffer other = allocator.Allocate(257);
            Assert.NotSame(first, Storage(other));
            Assert.Equal(29, view.Memory.Span[0]);
            Assert.Equal(baseline + 514, session.AllocatedBufferBytes);
            Assert.Throws<MediaMemoryLimitException>(() => allocator.Allocate(512));

            view.Dispose();
            using WritableMediaBuffer next = allocator.Allocate(257);
            Assert.Same(first, Storage(next));
            Assert.False(next.Span.ContainsAnyExcept((byte)0));
            other.Dispose();
            await session.DisposeAsync();
            Assert.Equal(257, session.AllocatedBufferBytes);
            next.Dispose();
            Assert.Equal(0, session.AllocatedBufferBytes);
        }

        [Fact]
        public async Task DifferentSizeEvictsIdleStorageWhenItWouldExceedTheSessionBudget()
        {
            FixtureDecoderFactory decoder = new();
            await using ShortReadSource source = new([.. "TEST"u8, 11]);
            await using VideoSession session = await Engine(decoder).OpenVideoAsync(source, 0, new() { BufferBudgetBytes = 1100 });
            MediaBufferAllocator allocator = Assert.IsType<MediaBufferAllocator>(decoder.Allocator);
            using WritableMediaBuffer original = allocator.Allocate(257);
            byte[] first = Storage(original);
            original.Dispose();
            using (WritableMediaBuffer larger = allocator.Allocate(1025))
            {
                Assert.Equal(1025, Storage(larger).Length);
            }
            using WritableMediaBuffer next = allocator.Allocate(257);
            Assert.NotSame(first, Storage(next));
        }

        [Fact]
        public async Task CallerSelectedUnpooledStorageIsPreserved()
        {
            FixtureDecoderFactory decoder = new();
            MediaBufferAllocator parent = new(1024);
            await using ShortReadSource source = new([.. "TEST"u8, 11]);
            await using VideoSession session = await Engine(decoder).OpenVideoAsync(source, parent, new(), 0);
            MediaBufferAllocator allocator = Assert.IsType<MediaBufferAllocator>(decoder.Allocator);
            using WritableMediaBuffer original = allocator.Allocate(257);
            byte[] first = Storage(original);
            original.Dispose();
            using WritableMediaBuffer next = allocator.Allocate(257);
            Assert.NotSame(first, Storage(next));
            Assert.Equal(session.AllocatedBufferBytes, parent.AllocatedBytes);
        }

        private static MediaEngine Engine(FixtureDecoderFactory decoder) =>
            new MediaEngineBuilder().AddContainer(new FixtureContainerFactory()).AddVideoDecoder(decoder).Build();

        private static byte[] Storage(WritableMediaBuffer buffer)
        {
            Assert.True(MemoryMarshal.TryGetArray<byte>(buffer.Memory, out ArraySegment<byte> segment));
            return Assert.IsType<byte[]>(segment.Array);
        }
    }
}
