// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs
{
    /// <summary>Supports separately encoded closed groups with one output packet per input frame.
    /// A fresh encoder starts at an arbitrary group index. The declaration validates the ordered
    /// output of all groups on the same stream clock.</summary>
    internal interface IIndependentVideoEncoder : IMediaEncoder<VideoFrame>
    {
        TimeSpan GroupInterval { get; }
        /// <summary>Maximum number of input frames needed by a group to produce its next packet.</summary>
        int MinimumBufferedFrames { get; }
        void StartGroup(long index);
        bool StartsGroup(MediaTimestamp timestamp, MediaTimestamp groupStart);
        void ValidatePacket(MediaPacket packet);
    }
}
