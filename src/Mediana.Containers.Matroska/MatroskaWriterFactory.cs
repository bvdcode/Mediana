// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    /// <summary>Writes FFV1 v3 and WebM codecs in Matroska. Seekable destinations get an index.
    /// Forward-only destinations get an open-ended segment. Supply interleaved packets in timestamp order.</summary>
    public class MatroskaWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.matroska.writer";
        public string FormatId => "matroska";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator) =>
            CreateWriter(destination, streams, allocator, webm: false);

        internal static MatroskaWriter CreateWriter(Stream destination, IReadOnlyList<EncodedStreamInfo> streams,
            MediaBufferAllocator allocator, bool webm)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite || destination.CanSeek && destination.Position != destination.Length)
            {
                throw new ArgumentException("Matroska output requires a writable destination positioned at its end.", nameof(destination));
            }
            if (streams.Count == 0) { throw new ArgumentException("At least one track is required.", nameof(streams)); }
            Dictionary<int, MatroskaMuxTrack> tracks = new(streams.Count);
            foreach (EncodedStreamInfo stream in streams)
            {
                ArgumentNullException.ThrowIfNull(stream);
                if (!tracks.TryAdd(stream.StreamIndex, MatroskaMuxTrack.Create(stream, tracks.Count + 1, webm)))
                {
                    throw new ArgumentException("Each output track requires a unique stream index.", nameof(streams));
                }
            }
            return new(destination, tracks, webm, allocator);
        }
    }
}
