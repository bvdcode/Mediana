// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    /// <summary>Reads VPx display flags while each block's prefix is still available.</summary>
    internal class MatroskaVideoVisibility(IRandomAccessByteSource source, MediaBufferAllocator allocator) : IDisposable
    {
        private WritableMediaBuffer? workspace;
        private readonly Range[] members = new Range[Vp9SuperframeIndex.MaximumFrames];

        public static int PrefixBytes(string codec) => codec switch
        {
            "vp8" => Vp8FrameTag.HeaderBytes,
            "vp9" => 1,
            _ => 0
        };

        public async ValueTask<bool> IsVisibleAsync(MatroskaBlockReader blocks, int frameIndex, string codec,
            bool invisible, CancellationToken token)
        {
            MatroskaFrameRange frame = blocks.GetFrame(frameIndex);
            ReadOnlyMemory<byte> prefix = await blocks.ReadFramePrefixAsync(frame, PrefixBytes(codec), token).ConfigureAwait(false);
            bool visible = codec switch
            {
                "vp8" when prefix.Length < Vp8FrameTag.HeaderBytes => throw new InvalidDataException("Truncated VP8 frame tag."),
                "vp8" => Vp8FrameTag.Read(prefix.Span, frame.Length).ShowFrame,
                "vp9" => await IsVp9VisibleAsync(frame, prefix, token).ConfigureAwait(false),
                _ => throw new NotSupportedException("This Matroska codec does not expose invisible-picture semantics.")
            };
            if (invisible && visible)
            {
                throw new InvalidDataException("The Matroska invisible flag disagrees with the coded picture's display flag.");
            }
            return visible;
        }

        private async ValueTask<bool> IsVp9VisibleAsync(MatroskaFrameRange frame, ReadOnlyMemory<byte> prefix, CancellationToken token)
        {
            if (frame.Length == 0)
            {
                throw new InvalidDataException("A VP9 packet must contain a coded frame.");
            }
            bool firstVisible = Vp9FramePrefix.Read(prefix.Span).ShowFrame;
            if (frame.Length == 1)
            {
                return firstVisible;
            }

            workspace ??= allocator.Allocate(Vp9SuperframeIndex.MaximumIndexBytes);
            Memory<byte> buffer = workspace.Memory;
            long end = frame.Offset + frame.Length;
            await source.ReadExactlyAtAsync(end - 1, buffer[^1..], token).ConfigureAwait(false);
            int bytes = Vp9SuperframeIndex.GetIndexLength(buffer.Span[^1]);
            if (bytes == 0 || bytes > frame.Length)
            {
                return firstVisible;
            }
            Memory<byte> tail = buffer[^bytes..];
            await source.ReadExactlyAtAsync(end - bytes, tail[..^1], token).ConfigureAwait(false);
            int count = Vp9SuperframeIndex.Read(tail.Span, frame.Length, members);
            bool visible = firstVisible;
            for (int member = 1; member < count; member++)
            {
                int offset = members[member].Start.GetOffset(frame.Length);
                await source.ReadExactlyAtAsync(frame.Offset + offset, buffer[..1], token).ConfigureAwait(false);
                if (Vp9FramePrefix.Read(buffer.Span[..1]).ShowFrame)
                {
                    if (visible)
                    {
                        throw new NotSupportedException("A VP9 access unit must contain at most one visible picture with its presentation timestamp.");
                    }
                    visible = true;
                }
            }
            return visible;
        }

        public void Dispose()
        {
            workspace?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
