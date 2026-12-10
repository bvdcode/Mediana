// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Security.Cryptography;
using Mediana.Codecs.Av1;
using Mediana.Containers;
using Mediana.Containers.Av1;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.OperationComparison
{
    internal static class Av1TileListComparison
    {
        internal static async Task RunAsync(string input, string output, int anchorCount, bool digest)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(anchorCount);
            MediaBufferAllocator allocator = new(long.MaxValue, MemoryPool<byte>.Shared);
            using IncrementalHash? hash = digest ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) : null;
            await using Stream destination = digest ? Stream.Null : new FileStream(output, FileMode.Create, FileAccess.Write,
                FileShare.None, bufferSize: 64 * 1024, useAsync: true);
            int pictures = 0;
            long bytes = 0;
            await using (RandomAccessStreamByteSource source = new(File.OpenRead(input)))
            await using (IContainerReader reader = await new Av1AnnexBReaderFactory().OpenAsync(source, allocator))
            using (Av1TileListDecoder decoder = new(allocator))
            {
                for (int index = 0; index < anchorCount; index++)
                {
                    using MediaPacket anchor = await reader.ReadPacketAsync() ?? throw new InvalidDataException("The AV1 anchor sequence is incomplete.");
                    decoder.AddAnchor(anchor.Data.Span);
                }
                using (MediaPacket camera = await reader.ReadPacketAsync() ?? throw new InvalidDataException("The AV1 camera header is missing."))
                {
                    decoder.PrepareCamera(camera.Data.Span);
                }
                while (await reader.ReadPacketAsync() is MediaPacket packet)
                {
                    using (packet)
                    using (Av1TileListFrame picture = decoder.Decode(packet.Data.Span))
                    {
                        bytes = checked(bytes + await WriteTilesAsync(picture, destination, hash));
                        pictures++;
                    }
                }
            }
            if (pictures == 0 || allocator.AllocatedBytes != 0)
            {
                throw new InvalidDataException("The AV1 tile-list decode produced no pictures or retained allocator storage.");
            }
            if (hash is not null)
            {
                await File.WriteAllTextAsync(output, Convert.ToHexStringLower(hash.GetHashAndReset()) + "\n");
            }
            await destination.FlushAsync();
            await Console.Out.WriteLineAsync(FormattableString.Invariant($"pictures={pictures}; eof=true; bytes={bytes}"));
        }

        private static async ValueTask<long> WriteTilesAsync(Av1TileListFrame picture, Stream destination, IncrementalHash? hash)
        {
            VideoFrame frame = picture.Frame;
            int columns = frame.Format.Width / picture.TileWidth;
            int tileRows = frame.Format.Height / picture.TileHeight;
            ReadOnlyMemory<byte> pixels = frame.Data;
            long bytes = 0;
            for (int tile = 0; tile < picture.TileCount; tile++)
            {
                for (int plane = 0; plane < frame.Planes.Count; plane++)
                {
                    PlaneLayout layout = frame.Planes[plane];
                    int rowBytes = layout.RowBytes / columns;
                    int rows = layout.Height / tileRows;
                    int left = tile % columns * rowBytes;
                    int top = tile / columns * rows;
                    for (int row = 0; row < rows; row++)
                    {
                        int offset = layout.Offset + (top + row) * layout.Stride + left;
                        ReadOnlyMemory<byte> data = pixels.Slice(offset, rowBytes);
                        if (hash is null)
                        {
                            await destination.WriteAsync(data);
                        }
                        else
                        {
                            hash.AppendData(data.Span);
                        }
                    }
                    bytes += checked(rowBytes * rows);
                }
            }
            return bytes;
        }
    }
}
