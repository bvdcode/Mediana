// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana
{
    internal class VisualAnimationFrameReader
    {
        private readonly VisualSession session;
        private readonly IImageSequenceEncoder encoder;
        private readonly MediaBufferAllocator allocator;
        private readonly VisualExportOptions options;
        private readonly Func<MediaDuration, ValueTask> reportProgress;
        private readonly VideoFrameTimeQuantizer clock;

        internal VisualAnimationFrameReader(VisualSession session, IImageSequenceEncoder encoder,
            MediaBufferAllocator allocator, VisualExportOptions options, Func<MediaDuration, ValueTask> reportProgress)
        {
            this.session = session;
            this.encoder = encoder;
            this.allocator = allocator;
            this.options = options;
            this.reportProgress = reportProgress;
            clock = new(encoder.DurationTimeBase);
        }

        internal long Count { get; private set; }
        internal long Ticks { get; private set; }
        internal int Width { get; private set; }
        internal int Height { get; private set; }
        internal MediaTimestamp? FirstTimestamp { get; private set; }
        internal MediaDuration Duration => new(Ticks, encoder.DurationTimeBase);

        internal async IAsyncEnumerable<VideoFrame> ReadAsync([EnumeratorCancellation] CancellationToken token)
        {
            while (await session.ReadFrameAsync(token).ConfigureAwait(false) is VideoFrame frame)
            {
                using (frame)
                using (VideoFrame pixels = VisualFramePreparation.Apply(frame,
                    session.DisplayMatrix ?? throw new NotSupportedException("The video stream has no display transform interpretation."),
                    false, options, allocator, token))
                using (VideoFrame timed = clock.Apply(pixels))
                {
                    if (Count == 0)
                    {
                        FirstTimestamp = timed.Timestamp;
                        Width = timed.Format.Width;
                        Height = timed.Format.Height;
                    }
                    yield return timed;
                    Count = checked(Count + 1);
                    Ticks = checked(Ticks + timed.Duration!.Value.Value);
                    await reportProgress(Duration).ConfigureAwait(false);
                }
            }
        }
    }
}
