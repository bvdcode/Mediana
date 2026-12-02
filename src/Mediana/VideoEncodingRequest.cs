// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Timing;
using Mediana.Processing;

namespace Mediana
{
    public class VideoEncodingRequest : MediaTrackRequest
    {
        public VideoEncodingRequest(int inputStreamIndex, int outputStreamIndex, IVideoEncoderFactory encoder,
            VideoPreparationOptions? preparation = null, TimeBase? outputTimeBase = null,
            VideoIntervalAlignment intervalAlignment = VideoIntervalAlignment.ClipDisplayDuration) : base(inputStreamIndex, outputStreamIndex)
        {
            ArgumentNullException.ThrowIfNull(encoder);
            if (!Enum.IsDefined(intervalAlignment)) { throw new ArgumentOutOfRangeException(nameof(intervalAlignment)); }
            Encoder = encoder;
            Preparation = preparation ?? new();
            outputTimeBase?.Validate();
            OutputTimeBase = outputTimeBase;
            IntervalAlignment = intervalAlignment;
        }

        /// <summary>Prepare up to one following frame concurrently with encoding the current frame.</summary>
        public bool OverlapPreparation { get; init; }
        internal bool BufferPreparedFrames { get; init; }
        internal int? IndependentGroupFrameCapacity { get; init; }
        internal bool DiscardUnusedPreroll { get; init; }
        internal IndexedVideoEncodingOptions? IndexedGroups { get; init; }
        public IVideoEncoderFactory Encoder { get; }
        public VideoPreparationOptions Preparation { get; }
        /// <summary>An explicit exact output clock. Null derives it from indexed times and selected bounds.
        /// No frame timestamps are rounded to fit this clock.</summary>
        public TimeBase? OutputTimeBase { get; }
        public VideoIntervalAlignment IntervalAlignment { get; }
        internal override ValueTask<ProcessedMediaTrack> OpenAsync(MediaEngine engine, MediaTrackInput input, CancellationToken token) =>
            engine.OpenVideoTrackAsync(this, input, token);
    }
}
