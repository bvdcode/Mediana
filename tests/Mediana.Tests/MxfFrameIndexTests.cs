// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Containers;
using Mediana.Containers.Mxf;
using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Tests
{
    public class MxfFrameIndexTests
    {
        [Fact]
        public async Task IndexedOpeningSkipsSystemItemsAfterMappingTheFirstEditUnit()
        {
            byte[] data = await ReadAsync();
            await using TrackingRandomAccessSource source = new(data);
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            byte[] system = Convert.FromHexString("060E2B34020501010D01030104010100");
            int first = Find(data, system);
            int second = first + system.Length + Find(data.AsSpan(first + system.Length), system);
            Assert.Contains(source.Reads, read => read.Offset == first);
            Assert.DoesNotContain(source.Reads, read => read.Offset == second);
            Assert.InRange(source.Reads.Count, 1, 110);
            Assert.InRange(source.Reads.Sum(read => read.Length), 1, 10_000);
            await CheckLastUnitAsync(reader, data);
        }

        [Theory]
        [InlineData("3F09001A0000000300000006", 1, 0x39)]
        [InlineData("3F09001A0000000300000006", 29, 1)]
        [InlineData("060E2B34020501010D01020101030400", 51, 1)]
        public async Task PartialIndexesAndStaleFooterHintsKeepBothTracks(string signature, int offset, byte changed)
        {
            byte[] data = await ReadAsync();
            int start = Find(data, Convert.FromHexString(signature));
            data[start + offset] = changed;
            await using TrackingRandomAccessSource source = new(data, 13);
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            await CheckLastUnitAsync(reader, data);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(10)]
        [InlineData(14)]
        public async Task InvalidStreamAndSliceOffsetsCannotSubstituteAPacket(int offset)
        {
            byte[] data = await ReadAsync();
            const int Stride = 15;
            int entries = Find(data, Convert.FromHexString("3F0A017F000000190000000F")) + 12;
            data[entries + 2 * Stride + offset] ^= 1;
            await using TrackingRandomAccessSource source = new(data, 7);
            MediaBufferAllocator budget = new(1 << 20);
            await Assert.ThrowsAsync<InvalidDataException>(() => new MxfReaderFactory().OpenAsync(source, budget).AsTask());
            Assert.Equal(0, budget.AllocatedBytes);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(15, 1)]
        [InlineData(16, 0x80)]
        [InlineData(18, 2)]
        public async Task IndexedAvcRequiresTheExpectedKeyAndLengthBeforeTheSoundElement(int offset, byte value)
        {
            byte[] data = await ReadAsync();
            int key = SecondPictureKey(data);
            data[key + offset] = value;
            await using TrackingRandomAccessSource source = new(data, 7);
            MediaBufferAllocator budget = new(1 << 20);
            await Assert.ThrowsAsync<InvalidDataException>(() => new MxfReaderFactory().OpenAsync(source, budget).AsTask());
            Assert.Equal(0, budget.AllocatedBytes);
        }

        [Fact]
        public async Task IndexedAvcUsesTheActualBerWidthForTheSliceAndThePacketRange()
        {
            byte[] data = await ReadAsync();
            int key = SecondPictureKey(data);
            int length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(key + 18));
            byte[] expected = data.AsSpan(key + 20, length).ToArray();
            data[key + 16] = 0x88;
            BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(key + 17), (ulong)length);
            expected.CopyTo(data, key + 25);
            await using TrackingRandomAccessSource source = new(data, 7);
            await using IContainerReader reader = await new MxfReaderFactory().OpenAsync(source, new(1 << 20));
            IIndexedPacketRangeReader packets = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
            Assert.Equal(25, packets.GetPacketCount(0));
            using MediaPacket packet = await packets.ReadPacketAtAsync(0, 1);
            Assert.Equal(expected, packet.Data.ToArray());
            await CheckLastUnitAsync(reader, data);
        }

        private static int SecondPictureKey(ReadOnlySpan<byte> data)
        {
            byte[] picture = Convert.FromHexString("060E2B34010201010D01030115010500");
            int afterFirst = Find(data, picture) + picture.Length;
            return afterFirst + Find(data[afterFirst..], picture);
        }

        [Fact]
        public async Task CancellationDuringDirectPacketLookupReturnsAllPages()
        {
            byte[] data = await ReadAsync();
            byte[] sound = Convert.FromHexString("060E2B34010201010D01030116010300");
            int last = data.AsSpan().LastIndexOf(sound);
            Assert.True(last > 0);
            using CancellationTokenSource cancellation = new();
            await using TrackingRandomAccessSource source = new(data);
            source.AfterRead = () =>
            {
                if (source.Reads[^1].Offset == last) { cancellation.Cancel(); }
            };
            MediaBufferAllocator budget = new(1 << 20);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                new MxfReaderFactory().OpenAsync(source, budget, cancellation.Token).AsTask());
            Assert.Equal(0, budget.AllocatedBytes);
        }

        private static async Task CheckLastUnitAsync(IContainerReader reader, byte[] data)
        {
            IIndexedPacketRangeReader packets = Assert.IsAssignableFrom<IIndexedPacketRangeReader>(reader);
            Assert.Equal(25, packets.GetPacketCount(0));
            Assert.Equal(25, packets.GetPacketCount(1));
            using MediaPacket picture = await packets.ReadPacketAtAsync(0, 24);
            using MediaPacket sound = await packets.ReadPacketAtAsync(1, 24);
            VerifyPayload(data, "060E2B34010201010D01030115010500", picture);
            VerifyPayload(data, "060E2B34010201010D01030116010300", sound);
        }

        private static void VerifyPayload(byte[] data, string signature, MediaPacket packet)
        {
            int key = data.AsSpan().LastIndexOf(Convert.FromHexString(signature));
            Assert.True(key > 0);
            uint length = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(key + 16));
            Assert.Equal(0x83000000U + (uint)packet.Data.Length, length);
            Assert.True(data.AsSpan(key + 20, packet.Data.Length).SequenceEqual(packet.Data.Span));
        }

        private static int Find(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
        {
            int start = data.IndexOf(signature);
            Assert.True(start >= 0);
            return start;
        }

        private static Task<byte[]> ReadAsync() =>
            File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "Mxf", "av.mxf"));
    }
}
