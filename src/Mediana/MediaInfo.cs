// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Collections.ObjectModel;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;

namespace Mediana
{
    /// <summary>Immutable header metadata. Survives source/session disposal and does not retain media buffers.</summary>
    public class MediaInfo
    {
        internal MediaInfo(ContainerInfo container, IReadOnlyList<EncodedStreamInfo> streams, Dictionary<int, StreamMetadata> streamMetadata)
        {
            if (container.StreamInfo is not null)
            {
                HashSet<int> indices = streams.Select(stream => stream.StreamIndex).ToHashSet();
                if (container.StreamInfo.Keys.Any(index => !indices.Contains(index)))
                {
                    throw new InvalidOperationException("Container metadata refers to an undeclared stream index.");
                }
            }
            Container = container;
            Streams = Array.AsReadOnly(streams.ToArray());
            PrimaryVideoStream = new ContainerStreamSelection(MediaKind.Video).Find(Streams);
            PrimaryAudioStream = new ContainerStreamSelection(MediaKind.Audio).Find(Streams);
            StreamMetadata = new ReadOnlyDictionary<int, StreamMetadata>(streamMetadata);
        }

        internal MediaInfo(ImageInfo image)
        {
            Image = image;
            Streams = Array.Empty<EncodedStreamInfo>();
            StreamMetadata = ReadOnlyDictionary<int, StreamMetadata>.Empty;
        }

        /// <summary>Container metadata, or null for an image/document input.</summary>
        public ContainerInfo? Container { get; }
        /// <summary>Image/document metadata, or null for a packet container. Exactly one representation is present.</summary>
        public ImageInfo? Image { get; }
        /// <summary>Extensible native properties from the inspected media, independent of its representation.</summary>
        public MediaMetadata Metadata => Image?.Metadata ?? Container?.Metadata ?? MediaMetadata.Empty;
        /// <summary>Container presentation duration from a declaration or complete packet index.</summary>
        public MediaDuration? Duration => Container?.DeclaredDuration ?? Container?.IndexedDuration;
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }
        /// <summary>Default video track in container order. Pictures and attachments are not tracks.</summary>
        public EncodedStreamInfo? PrimaryVideoStream { get; }
        /// <summary>Default audio track in container order, independent of decoder availability.</summary>
        public EncodedStreamInfo? PrimaryAudioStream { get; }
        /// <summary>Codec header facts keyed by stream index. Missing entries mean neither container framing
        /// nor registered codec metadata readers established parameters for that stream.</summary>
        public IReadOnlyDictionary<int, StreamMetadata> StreamMetadata { get; }
    }
}
