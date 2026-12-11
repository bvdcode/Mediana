// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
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
            {
                uint id = (uint)index + 1;
                return stream.Kind switch
                {
                    MediaKind.Video => (Mp4TrackDefinition)new Mp4VideoTrackDefinition(stream, stream.VideoFormat ??
                        throw new NotSupportedException("Movie writing requires a declared video format."), id, quickTime),
                    MediaKind.Audio when stream.CodecId == AlacConfiguration.CodecId => new Mp4AlacTrackDefinition(stream, id),
                    MediaKind.Audio => new Mp4AudioTrackDefinition(stream, id),
                    _ => throw new NotSupportedException("This MP4 writer accepts encoded audio and video tracks.")
                };
            }).ToArray();
            return new Mp4ClassicWriter(destination, definitions, allocator, quickTime);
        }
    }
}
