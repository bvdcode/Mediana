// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaClusterDirectory : IDisposable
    {
        private readonly MatroskaIndexTable<(long Offset, EbmlElement Cluster, ulong? Time)> clusters;
        private readonly MatroskaIndexTable<MatroskaCuePoint> cues;
        private bool ordered = true;

        public MatroskaClusterDirectory(MediaBufferAllocator allocator, int maximumBytes)
        {
            MatroskaIndexBudget budget = new(allocator, maximumBytes);
            clusters = new(budget);
            cues = new(budget);
        }

        public int Count => clusters.Count;
        public EbmlElement this[int index] => clusters.Get(index).Cluster;
        public void Add(long offset, EbmlElement cluster) => clusters.Add((offset, cluster, null));

        public long? TrailingCuesOffset { get; private set; }
        public long FirstCluster => clusters.Get(0).Offset;
        public MatroskaCuePoint GetCue(int index) => cues.Get(index);

        public int SelectTrack(ulong track, long end, CancellationToken token)
        {
            if (Count == 0) { throw new NotSupportedException("The Matroska segment has no clusters."); }
            int count = 0;
            for (int i = 0; i < cues.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                MatroskaCuePoint point = cues.Get(i);
                if (point.Track != track) { continue; }
                if (!ordered || point.Offset < FirstCluster || point.Offset >= end ||
                    count > 0 && (point.Time <= cues.Get(count - 1).Time || point.Offset < cues.Get(count - 1).Offset))
                {
                    throw new InvalidDataException("Deferred indexing requires ordered video cues within the Matroska segment.");
                }
                cues.Set(count++, point);
            }
            if (count == 0) { throw new CueIndexUnavailableException("The selected video track has no Matroska cues."); }
            return count;
        }

        public async ValueTask ReadCuesAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            EbmlElement segment, long offset, EbmlElement element, int width, MatroskaReadOptions options,
            MatroskaElementBudget budget, CancellationToken token)
        {
            if (element.DataSize is not > 0) { return; }
            if (element.EndOffset == (segment.EndOffset ?? source.Length)) { TrailingCuesOffset = offset; }
            await using ReadAheadByteSource local = new(source, allocator, (int)Math.Min(16384, element.DataSize.Value));
            using MatroskaMetadataReader reader = new(local, allocator, options.MetadataLimits, width, budget);
            long position = element.DataOffset;
            while (await reader.ReadChildAsync(element, position, token).ConfigureAwait(false) is EbmlElement child)
            {
                position = child.EndOffset!.Value;
                if (child.Id != 0xBB) { continue; }
                ulong? time = null;
                int first = cues.Count;
                long cursor = child.DataOffset;
                while (await reader.ReadChildAsync(child, cursor, token).ConfigureAwait(false) is EbmlElement field)
                {
                    cursor = field.EndOffset!.Value;
                    if (field.Id == 0xB3) { time = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false); }
                    if (field.Id == 0xB7)
                    {
                        await ReadPositionAsync(reader, field, segment.DataOffset, token).ConfigureAwait(false);
                    }
                }
                if (time is null || first != 0 && time.Value < cues.Get(first - 1).Time) { ordered = false; }
                for (int index = first; index < cues.Count; index++)
                {
                    cues.Set(index, cues.Get(index) with { Time = time.GetValueOrDefault() });
                }
            }
        }

        private async ValueTask ReadPositionAsync(MatroskaMetadataReader reader, EbmlElement position,
            long origin, CancellationToken token)
        {
            ulong? track = null;
            ulong? offset = null;
            ulong? blockPosition = null;
            long cursor = position.DataOffset;
            while (await reader.ReadChildAsync(position, cursor, token).ConfigureAwait(false) is EbmlElement field)
            {
                cursor = field.EndOffset!.Value;
                if (field.Id == 0xF7) { track = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false); }
                if (field.Id == 0xF0) { blockPosition = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false); }
                if (field.Id == 0xF1) { offset = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false); }
            }
            if (track is > 0 && offset is ulong relative && relative <= (ulong)(long.MaxValue - origin))
            {
                cues.Add(new(0, track.Value, origin + (long)relative, blockPosition));
            }
        }

        public int? FindCue(ulong track, ulong ticks, bool after, CancellationToken token)
        {
            if (!ordered) { return null; }
            int low = 0;
            int high = cues.Count;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                ulong time = cues.Get(mid).Time;
                if (time < ticks || !after && time == ticks) { low = mid + 1; }
                else { high = mid; }
            }
            for (int i = after ? low : low - 1; (uint)i < (uint)cues.Count; i += after ? 1 : -1)
            {
                token.ThrowIfCancellationRequested();
                MatroskaCuePoint point = cues.Get(i);
                if (point.Track != track) { continue; }
                int left = 0;
                int right = Count;
                while (left < right)
                {
                    int mid = left + (right - left) / 2;
                    if (clusters.Get(mid).Offset < point.Offset) { left = mid + 1; }
                    else { right = mid; }
                }
                if (left < Count && clusters.Get(left).Offset == point.Offset) { return left; }
            }
            return null;
        }

        public async ValueTask<int> FindClusterAsync(MatroskaMetadataReader reader, ulong ticks, CancellationToken token)
        {
            int low = 0;
            int high = Count;
            while (low < high)
            {
                token.ThrowIfCancellationRequested();
                int mid = low + (high - low) / 2;
                (long offset, EbmlElement cluster, ulong? time) = clusters.Get(mid);
                if (time is null)
                {
                    long position = cluster.DataOffset;
                    while (await reader.ReadChildAsync(cluster, position, token, verifyChecksum: false).ConfigureAwait(false) is EbmlElement field)
                    {
                        if (field.Id == 0xE7)
                        {
                            time = await reader.ReadUnsignedAsync(field, 0, token).ConfigureAwait(false);
                            clusters.Set(mid, (offset, cluster, time));
                            break;
                        }
                        position = field.EndOffset!.Value;
                    }
                    if (time is null) { throw new InvalidDataException("A Matroska Cluster requires a Timestamp."); }
                }
                if (time <= ticks) { low = mid + 1; }
                else { high = mid; }
            }
            return Math.Max(0, low - 1);
        }

        public void Dispose()
        {
            clusters.Dispose();
            cues.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
