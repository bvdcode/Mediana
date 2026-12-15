// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    internal class VideoFrameConversion(VideoFormat source, VideoFormat output, MediaBufferAllocator allocator,
        Action<VideoFrame, Span<byte>, PlaneLayout[], CancellationToken> convert)
    {
        private readonly PlaneLayout[] planes = output.CreateTightLayout();

        internal VideoFrame Apply(VideoFrame input, CancellationToken token)
        {
            Validate(input, token);
            using WritableMediaBuffer storage = allocator.Allocate(checked((int)planes[^1].EndOffset));
            convert(input, storage.Span, planes, token);
            token.ThrowIfCancellationRequested();
            using MediaBuffer buffer = storage.Publish();
            return new(output, buffer, planes, input.Timestamp, input.Duration, input.Presentation);
        }

        internal void Write(VideoFrame input, Span<byte> destination, CancellationToken token)
        {
            Validate(input, token);
            int length = checked((int)planes[^1].EndOffset);
            if (destination.Length < length || input.Data.Span.Overlaps(destination[..length]))
            {
                throw new ArgumentException("The output needs a separate buffer large enough for the tight layout.", nameof(destination));
            }
            convert(input, destination[..length], planes, token);
            token.ThrowIfCancellationRequested();
        }

        private void Validate(VideoFrame input, CancellationToken token)
        {
            ArgumentNullException.ThrowIfNull(input);
            token.ThrowIfCancellationRequested();
            if (!VideoFormatComparison.GeometryMatches(source, input.Format) ||
                source.GetColorInterpretation() != input.Format.GetColorInterpretation())
            {
                throw new NotSupportedException("The input frame differs from the configured video conversion.");
            }
        }
    }
}
