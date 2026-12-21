// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Mp4
{
    /// <summary>Copies a self-contained classic MP4 to a separate destination, placing its movie index before its media.
    /// Preserves tracks without parsing or decoding their sample descriptions. Borrows both streams.</summary>
    public static class Mp4FastStart
    {
        private static readonly Mp4ReaderFactory Reader = new();

        public static async Task CopyAsync(IRandomAccessByteSource source, Stream destination, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            if (!await CopyCoreAsync(source, destination, allocator, false, cancellationToken).ConfigureAwait(false))
            {
                throw new NotSupportedException("MP4 faststart relocation requires a non-fragmented MP4 movie.");
            }
        }

        /// <summary>Returns false without writing for other formats and fragmented movies.
        /// Invalid classic MP4 data and I/O failures propagate to the caller.</summary>
        public static Task<bool> TryCopyAsync(IRandomAccessByteSource source, Stream destination, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) => CopyCoreAsync(source, destination, allocator, true, cancellationToken);

        private static async Task<bool> CopyCoreAsync(IRandomAccessByteSource source, Stream destination, MediaBufferAllocator allocator,
            bool detectFormat, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite) { throw new ArgumentException("The destination must be writable.", nameof(destination)); }
            long length = source.Length ?? throw new NotSupportedException("MP4 relocation requires a known source length.");
            cancellationToken.ThrowIfCancellationRequested();
            if (detectFormat)
            {
                using WritableMediaBuffer prefix = allocator.Allocate(Reader.ProbeLength);
                Memory<byte> header = prefix.Memory[..(int)Math.Min(Reader.ProbeLength, length)];
                await source.ReadRequiredAtAsync(0, header, cancellationToken).ConfigureAwait(false);
                if (!Reader.CanRead(header.Span))
                {
                    return false;
                }
            }
            using WritableMediaBuffer buffer = allocator.Allocate((int)Math.Clamp(length, 16, 65536));
            long firstData = -1;
            long movie = -1;
            Mp4FileBox movieBox = default;
            List<Mp4DataRange> ranges = [];
            for (long offset = 0; offset < length;)
            {
                Mp4FileBox box = await Mp4FileBox.ReadAsync(source, offset, length, buffer.Memory[..16], cancellationToken).ConfigureAwait(false);
                switch (box.Type)
                {
                    case "moov":
                        if (movie >= 0) { throw new InvalidDataException("Duplicate MP4 movie index."); }
                        movie = offset;
                        movieBox = box;
                        break;
                    case "mdat":
                        if (firstData < 0) { firstData = offset; }
                        ranges.Add(new(offset + box.HeaderSize, box.Size - box.HeaderSize));
                        break;
                    case "moof" or "sidx" or "mfra":
                        return false;
                    case "meta":
                        using (WritableMediaBuffer metadata = allocator.Allocate(checked((int)(box.Size - box.HeaderSize))))
                        {
                            await source.ReadRequiredAtAsync(offset + box.HeaderSize, metadata.Memory, cancellationToken).ConfigureAwait(false);
                            Mp4ChunkRelocation.ValidateMetadata(metadata.Memory);
                        }
                        break;
                }
                offset += box.Size;
            }
            if (movie < 0 || firstData < 0) { throw new InvalidDataException("The MP4 requires movie and media data boxes."); }
            if (movie < firstData)
            {
                await CopyRangeAsync(0, length).ConfigureAwait(false);
                return true;
            }
            using WritableMediaBuffer original = allocator.Allocate(checked((int)(movieBox.Size - movieBox.HeaderSize)));
            await source.ReadRequiredAtAsync(movie + movieBox.HeaderSize, original.Memory, cancellationToken).ConfigureAwait(false);
            Mp4BoxWriter measure = new(default);
            bool promoteOffsets = length > uint.MaxValue;
            Mp4ChunkRelocation.WriteMovie(measure, original.Memory, promoteOffsets, null, cancellationToken);
            using WritableMediaBuffer relocated = allocator.Allocate(measure.Position);
            Mp4ChunkRelocation.WriteMovie(new(relocated.Memory), original.Memory, promoteOffsets, Relocate, cancellationToken);
            await CopyRangeAsync(0, firstData).ConfigureAwait(false);
            await destination.WriteAsync(relocated.Memory, cancellationToken).ConfigureAwait(false);
            await CopyRangeAsync(firstData, movie - firstData).ConfigureAwait(false);
            await CopyRangeAsync(movie + movieBox.Size, length - movie - movieBox.Size).ConfigureAwait(false);

            return true;

            ulong Relocate(ulong value)
            {
                long offset = checked((long)value);
                int low = 0;
                int high = ranges.Count;
                while (low < high)
                {
                    int middle = low + (high - low) / 2;
                    Mp4DataRange range = ranges[middle];
                    if (offset < range.Offset) { high = middle; }
                    else if (offset - range.Offset >= range.Length) { low = middle + 1; }
                    else { return checked((ulong)(offset + relocated.Memory.Length - (offset > movie ? movieBox.Size : 0))); }
                }
                throw new InvalidDataException("An MP4 chunk offset is outside the media data.");
            }

            async Task CopyRangeAsync(long offset, long count)
            {
                while (count > 0)
                {
                    Memory<byte> chunk = buffer.Memory[..(int)Math.Min(count, buffer.Memory.Length)];
                    await source.ReadRequiredAtAsync(offset, chunk, cancellationToken).ConfigureAwait(false);
                    await destination.WriteAsync(chunk, cancellationToken).ConfigureAwait(false);
                    offset += chunk.Length;
                    count -= chunk.Length;
                }
            }
        }
    }
}
