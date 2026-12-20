// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Execution;

namespace Mediana
{
    internal class DecodedFrameReader<TFrame>(MediaDecodePipeline<TFrame> pipeline, MediaReadBudget? budget)
        : IDisposable where TFrame : class, IDisposable
    {
        public static DecodedFrameReader<TFrame> Create(MediaDecodePipeline<TFrame> pipeline,
            MediaReadBudget? budget, MediaTimeRange? videoEdit, bool clip = false)
        {
            if (videoEdit is null)
            {
                return new(pipeline, budget);
            }
            if (pipeline is MediaDecodePipeline<VideoFrame> video &&
                new AlignedVideoReader(video, budget, videoEdit.Value, clip) is DecodedFrameReader<TFrame> aligned)
            {
                return aligned;
            }
            throw new ArgumentException("Video edit alignment requires a video decoder.", nameof(pipeline));
        }

        protected MediaDecodePipeline<TFrame> Pipeline { get; } = pipeline;
        public bool CanSeek => Pipeline.CanSeek;

        public virtual ValueTask<TFrame?> ReadAsync(CancellationToken token)
        {
            budget?.CountFrameRead();
            return Pipeline.ReadAsync(token);
        }

        public virtual ValueTask SeekAsync(MediaTimestamp target, CancellationToken token) =>
            Pipeline.SeekAsync(target, token);

        public void DiscardVideoPrerollBefore(MediaTimestamp start)
        {
            if (Pipeline.HasPendingRestart && GetPrerollBoundary(start) is MediaTimestamp boundary)
            {
                Pipeline.SetVideoPresentationStart(boundary);
            }
        }

        protected virtual MediaTimestamp? GetPrerollBoundary(MediaTimestamp start) => start;

        public void Dispose()
        {
            Pipeline.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
