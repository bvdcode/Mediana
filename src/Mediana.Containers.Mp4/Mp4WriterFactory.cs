// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Mp4
{
    /// <summary>Writes a self-contained faststart MP4 with encoded AVC, HEVC or AV1 video and AAC or ALAC audio tracks.
    /// Video declarations must include their opening format. Encoded payload is spooled on disk until the index is complete.</summary>
    public class Mp4WriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.mp4.writer";
        public string FormatId => "mp4";
        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
            => CreateClassic(destination, streams, allocator, quickTime: false);

        internal static IContainerWriter CreateClassic(Stream destination, IReadOnlyList<EncodedStreamInfo> streams,
            MediaBufferAllocator allocator, bool quickTime)
        {
            ArgumentNullException.ThrowIfNull(streams);
            Mp4TrackDefinition[] definitions = streams.Select((stream, index) =>
                Define(stream, stream.VideoFormat, (uint)index + 1, quickTime)).ToArray();
            return new Mp4ClassicWriter(destination, definitions, allocator, quickTime);
        }

        private static Mp4TrackDefinition Define(EncodedStreamInfo stream, VideoFormat? format, uint id, bool quickTime) =>
            stream.Kind switch
            {
                MediaKind.Video => new Mp4VideoTrackDefinition(stream, format ??
                    throw new NotSupportedException("Movie writing requires a declared video format."), id, quickTime),
                MediaKind.Audio when stream.CodecId == AlacConfiguration.CodecId => new Mp4AlacTrackDefinition(stream, id),
                MediaKind.Audio => new Mp4AudioTrackDefinition(stream, id),
                _ => throw new NotSupportedException("This MP4 writer accepts encoded audio and video tracks.")
            };

        /// <summary>Checks the track declaration and indexed sample clocks without reading or buffering media payload.</summary>
        public static string? GetCopyRestriction(IIndexedPacketTimingReader reader, int streamIndex,
            long firstPacket, long packetCount, VideoFormat? openingFormat = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentOutOfRangeException.ThrowIfNegative(firstPacket);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(packetCount);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(packetCount, reader.GetPacketCount(streamIndex) - firstPacket);
            EncodedStreamInfo stream = reader.Streams.Single(item => item.StreamIndex == streamIndex);
            try
            {
                Mp4ClassicTrack track = new(Define(stream, openingFormat ?? stream.VideoFormat, 1, false));
                for (long i = firstPacket; i < firstPacket + packetCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ContainerPacketTiming timing = reader.GetPacketTiming(streamIndex, i, cancellationToken);
                    if (timing.DecodeTime is null && reader is IIndexedDecodeTimingReader decode)
                    {
                        timing = timing with { DecodeTime = decode.GetDecodeTime(streamIndex, i, cancellationToken) };
                    }
                    track.Advance(timing, 0, 0);
                }
                return null;
            }
            catch (Exception error) when (error is NotSupportedException or InvalidDataException or OverflowException)
            {
                return error.Message;
            }
        }
    }
}
