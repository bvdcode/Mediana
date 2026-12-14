// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegSystemsIndexedReader(IRandomAccessByteSource source, MediaBufferAllocator allocator,
        MpegSystemsTrack[] tracks, List<MpegSystemsPacket> packets, ContainerInfo info, MpegSystemsTrackIndex[] indices)
        : MpegSystemsReader(source, allocator, tracks, packets, info), IIndexedPrerollReader,
            IIndexedVideoPresentationReader, IContainerPresentationReader
    {
        public static async ValueTask<IContainerReader> CreateIndexedAsync(IRandomAccessByteSource source, IRandomAccessByteSource indexSource,
            MediaBufferAllocator allocator, string formatId, MpegSystemsTrack[] tracks, List<MpegSystemsPacket> transport, CancellationToken token)
        {
            MpegSystemsTrackIndex[] indices = new MpegSystemsTrackIndex[tracks.Length];
            ContainerStreamInfo[] descriptions = new ContainerStreamInfo[tracks.Length];
            ILookup<int, MpegSystemsPacket> streams = transport.ToLookup(packet => packet.StreamIndex);
            List<MpegSystemsPacket> packets = [];
            MediaTimestamp? earliest = null;
            MediaTimestamp? latest = null;
            bool complete = true;
            for (int i = 0; i < tracks.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                MpegSystemsTrack track = tracks[i];
                MpegSystemsPacket[] fragments = streams[i].ToArray();
                MpegSystemsTrackIndex index;
                EncodedStreamFormat format = track.Stream.Format;
                if (format == StreamFormats.Mpeg1Video || format == StreamFormats.Mpeg2Video)
                {
                    index = await MpegSystemsVideoIndex.BuildAsync(new(indexSource, fragments),
                        track, format == StreamFormats.Mpeg2Video, allocator, token).ConfigureAwait(false);
                }
                else if (format == StreamFormats.Mp2ByteStream)
                {
                    index = await MpegSystemsMp2Index.BuildAsync(new(source, fragments), track, allocator, token).ConfigureAwait(false);
                }
                else
                {
                    index = new(fragments);
                }
                indices[i] = index;
                descriptions[i] = track.ApplyIndex(index);
                packets.AddRange(index.Packets);
                if (index.Presentation is MediaTimeRange range)
                {
                    if (earliest is null || range.Start.CompareTo(earliest.Value) < 0) { earliest = range.Start; }
                    if (latest is null || range.End.CompareTo(latest.Value) > 0) { latest = range.End; }
                }
                else { complete = false; }
            }
            MediaDuration? duration = complete && earliest is MediaTimestamp first && latest is MediaTimestamp last
                ? new MediaTimeRange(first, last).Duration : null;
            ContainerInfo info = new(formatId, null, null, descriptions, null, null, duration);
            return new MpegSystemsIndexedReader(source, allocator, tracks, packets, info, indices);
        }

        public long GetPacketCount(int streamIndex) => GetIndex(streamIndex).Packets.Count;

        public async ValueTask<MediaPacket> ReadPacketAtAsync(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                MpegSystemsPacket packet = GetPacket(streamIndex, packetIndex);
                return await ReadEntryAsync(packet, cancellationToken).ConfigureAwait(false);
            }
            finally { Exit(); }
        }

        public ContainerPacketTiming GetPacketTiming(int streamIndex, long packetIndex, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MpegSystemsPacket packet = GetPacket(streamIndex, packetIndex);
            return new(packet.PresentationTime, packet.DecodeTime, packet.Duration, packet.RandomAccess);
        }

        public MediaTimeRange? GetPresentationRange(int streamIndex, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return GetIndex(streamIndex).Presentation;
        }

        public long GetPresentationUnitCount(int streamIndex) => RequirePictures(streamIndex).Count;

        public ContainerVideoPresentationUnit GetPresentationUnit(int streamIndex, long presentationUnitIndex,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ContainerVideoPresentationUnit> pictures = RequirePictures(streamIndex);
            return pictures[RequireIndex(presentationUnitIndex, pictures.Count)];
        }

        public ContainerSeekPoint? FindSeekPoint(int streamIndex, MediaTimestamp target, long beforePacketIndex,
            CancellationToken cancellationToken = default)
        {
            target.TimeBase.Validate();
            MpegSystemsTrackIndex index = GetIndex(streamIndex);
            ArgumentOutOfRangeException.ThrowIfNegative(beforePacketIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(beforePacketIndex, index.Packets.Count);
            return index.FindSeekPoint(streamIndex, target, (int)beforePacketIndex, cancellationToken);
        }

        public ContainerSeekPoint GetPrerollStart(int streamIndex, long outputPacketIndex, int minimumPrecedingPackets,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentOutOfRangeException.ThrowIfNegative(minimumPrecedingPackets);
            MpegSystemsTrackIndex index = GetIndex(streamIndex);
            if (!index.Framed) { throw new NotSupportedException("MPEG program stream preroll requires indexed access units."); }
            int output = RequireIndex(outputPacketIndex, index.Packets.Count);
            int first = Math.Max(0, output - minimumPrecedingPackets);
            MediaTimestamp time = index.Packets[first].PresentationTime
                ?? throw new InvalidDataException("The MPEG program stream preroll packet has no presentation timestamp.");
            return new(streamIndex, first, time);
        }

        private MpegSystemsTrackIndex GetIndex(int streamIndex)
        {
            RequireActive();
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(streamIndex, indices.Length);
            return indices[streamIndex];
        }

        private IReadOnlyList<ContainerVideoPresentationUnit> RequirePictures(int streamIndex) => GetIndex(streamIndex).Pictures
            ?? throw new NotSupportedException("The MPEG program stream track has no displayed-picture index.");

        private MpegSystemsPacket GetPacket(int streamIndex, long index)
        {
            IReadOnlyList<MpegSystemsPacket> entries = GetIndex(streamIndex).Packets;
            return entries[RequireIndex(index, entries.Count)];
        }

        private static int RequireIndex(long index, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
            return (int)index;
        }

        protected override void ReleaseIndex() => Array.Clear(indices);
    }
}
