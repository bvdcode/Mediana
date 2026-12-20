// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using System.Text.Unicode;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana.Containers.Ape
{
    internal static class ApeTag
    {
        private const int HeaderBytes = 32;
        private const int WindowBytes = 4096;
        private const int ItemHeaderBytes = 8;
        private const int MinimumKeyBytes = 2;
        private const int MaximumKeyBytes = 255;
        private const int MinimumItemBytes = ItemHeaderBytes + MinimumKeyBytes + 1;
        private const uint HasHeader = 1u << 31;
        private const uint IsHeader = 1u << 29;
        private const uint ReadOnlyFlag = 1;

        internal static bool HasSignaturePrefix(ReadOnlySpan<byte> data) =>
            data.StartsWith("APETAGE"u8);

        internal static async ValueTask<(IReadOnlyList<MediaTag> Tags, int EncodedBytes)> ReadAsync(
            IByteSource source, ReadOnlyMemory<byte> prefix, long offset, MediaBufferAllocator allocator,
            long maximumBytes, int maximumItems, int maximumTextBytes, CancellationToken token)
        {
            using WritableMediaBuffer header = allocator.Allocate(HeaderBytes);
            prefix.CopyTo(header.Memory);
            await source.ReadExactlyAsync(header.Memory[prefix.Length..], token).ConfigureAwait(false);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(header.Span[12..]);
            uint count = BinaryPrimitives.ReadUInt32LittleEndian(header.Span[16..]);
            uint flags = BinaryPrimitives.ReadUInt32LittleEndian(header.Span[20..]);
            if (!header.Span.StartsWith("APETAGEX"u8) || BinaryPrimitives.ReadUInt32LittleEndian(header.Span[8..]) != 2000 ||
                (flags & ~ReadOnlyFlag) != (HasHeader | IsHeader) || header.Span[24..].ContainsAnyExcept((byte)0) ||
                size < HeaderBytes || count > (size - HeaderBytes) / MinimumItemBytes)
            {
                throw new InvalidDataException("Invalid APEv2 header.");
            }
            long encodedBytes = HeaderBytes + (long)size;
            if (encodedBytes > maximumBytes || encodedBytes > int.MaxValue || count > maximumItems)
            {
                throw new NotSupportedException("The APEv2 tag exceeds the configured metadata limits.");
            }
            if (source.Length is long length && encodedBytes > length - offset)
            {
                throw new InvalidDataException("The APEv2 tag exceeds the input length.");
            }

            BinaryPrimitives.WriteUInt32LittleEndian(header.Span[20..], flags & ~IsHeader);
            using WritableMediaBuffer scratch = allocator.Allocate(Math.Min((int)size, WindowBytes));
            ApeItemReader items = new(source, scratch.Memory, (int)size - HeaderBytes);
            List<MediaTag> tags = await ReadItemsAsync(items, allocator, (int)count, maximumTextBytes, token).ConfigureAwait(false);
            await source.ReadExactlyAsync(scratch.Memory[..HeaderBytes], token).ConfigureAwait(false);
            if (!header.Span.SequenceEqual(scratch.Span[..HeaderBytes]))
            {
                throw new InvalidDataException("The APEv2 footer does not match its header.");
            }
            return (tags, (int)encodedBytes);
        }

        private static async ValueTask<List<MediaTag>> ReadItemsAsync(ApeItemReader items, MediaBufferAllocator allocator,
            int count, int maximumTextBytes, CancellationToken token)
        {
            using MediaBufferBuilder value = new(allocator);
            List<MediaTag> tags = [];
            HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < count; i++)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlyMemory<byte> item = await items.PeekAsync(ItemHeaderBytes + MaximumKeyBytes + 1, token).ConfigureAwait(false);
                if (item.Length < MinimumItemBytes)
                {
                    throw new InvalidDataException("Incomplete APEv2 item.");
                }
                uint valueLength = BinaryPrimitives.ReadUInt32LittleEndian(item.Span);
                uint itemFlags = BinaryPrimitives.ReadUInt32LittleEndian(item.Span[4..]);
                string key = ReadKey(item.Span[ItemHeaderBytes..]);
                items.Advance(ItemHeaderBytes + key.Length + 1);
                if (!keys.Add(key) || valueLength > items.Remaining || (itemFlags & ~7u) != 0)
                {
                    throw new InvalidDataException("Invalid APEv2 item.");
                }
                switch ((itemFlags >> 1) & 3)
                {
                    case 0:
                    case 2:
                        if (valueLength > maximumTextBytes)
                        {
                            throw new NotSupportedException("The APEv2 text exceeds the configured limit.");
                        }
                        ReadOnlyMemory<byte> text = await items.ReadValueAsync((int)valueLength, value, token).ConfigureAwait(false);
                        if (!Utf8.IsValid(text.Span))
                        {
                            throw new InvalidDataException("Invalid APEv2 UTF-8 text.");
                        }
                        tags.Add(new MediaTag("apev2", key, Encoding.UTF8.GetString(text.Span).Split('\0')));
                        break;
                    case 1:
                        await items.ReadValueAsync((int)valueLength, null, token).ConfigureAwait(false);
                        break;
                    default:
                        throw new InvalidDataException("Reserved APEv2 item type.");
                }
            }
            if (items.Remaining != 0)
            {
                throw new InvalidDataException("Unexpected data after the APEv2 items.");
            }
            return tags;
        }

        private static string ReadKey(ReadOnlySpan<byte> data)
        {
            int length = data.IndexOf((byte)0);
            if (length is < MinimumKeyBytes or > MaximumKeyBytes ||
                data[..length].ContainsAnyExceptInRange((byte)' ', (byte)'~'))
            {
                throw new InvalidDataException("Invalid APEv2 key.");
            }
            string key = Encoding.ASCII.GetString(data[..length]);
            if (key is "OggS" or "TAG" or "ID3" or "MP+")
            {
                throw new InvalidDataException("Reserved APEv2 key.");
            }
            return key;
        }
    }
}
