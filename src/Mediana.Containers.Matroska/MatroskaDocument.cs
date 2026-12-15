// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers.Matroska
{
    internal record MatroskaDocument(MatroskaHeader Header, EbmlElement Segment, MatroskaPacketIndex? Index,
        MatroskaCodecConfiguration[] Configurations, MatroskaSegmentMetadata Metadata, IReadOnlyList<MatroskaTrack> Tracks,
        IReadOnlyList<MatroskaAttachmentInfo> Attachments);
}
