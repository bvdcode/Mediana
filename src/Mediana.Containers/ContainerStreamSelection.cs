// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers
{
    /// <summary>Identifies one stream by kind and its original index. A null index selects the first stream of that kind.</summary>
    public record ContainerStreamSelection
    {
        public ContainerStreamSelection(MediaKind kind, int? streamIndex = null)
        {
            if (!Enum.IsDefined(kind))
            {
                throw new ArgumentOutOfRangeException(nameof(kind));
            }
            if (streamIndex is < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(streamIndex));
            }
            Kind = kind;
            StreamIndex = streamIndex;
        }

        public MediaKind Kind { get; }
        public int? StreamIndex { get; }

        /// <summary>Resolves a track in declaration order, independently of decoder availability.</summary>
        public EncodedStreamInfo? Find(IEnumerable<EncodedStreamInfo> streams)
        {
            ArgumentNullException.ThrowIfNull(streams);
            foreach (EncodedStreamInfo stream in streams)
            {
                if (stream.Kind == Kind && (StreamIndex is null || stream.StreamIndex == StreamIndex))
                {
                    return stream;
                }
            }
            return null;
        }
    }
}
