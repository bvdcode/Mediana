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
            bool visible = codec == "vp9"
                ? await IsVp9VisibleAsync(frame, prefix, token).ConfigureAwait(false)
                : ReadVp8(codec, prefix.Span, frame.Length);
            return ValidateVisibility(invisible, visible);
        }

        public static bool ReadBuffered(ReadOnlySpan<byte> data, string codec, bool invisible)
        {
            if (codec != "vp9")
            {
                return ValidateVisibility(invisible, ReadVp8(codec, data, data.Length));
            }
            bool visible = Vp9FramePrefix.Read(data).ShowFrame;
            if (Vp9SuperframeIndex.GetIndexLength(data[^1]) > 0)
            {
                Span<Range> frames = stackalloc Range[Vp9SuperframeIndex.MaximumFrames];
                int count = Vp9SuperframeIndex.Read(data, data.Length, frames);
                for (int i = 1; i < count; i++)
                {
                    visible = IncludeMember(visible, Vp9FramePrefix.Read(data[frames[i]]).ShowFrame);
                }
            }
            return ValidateVisibility(invisible, visible);
        }

        private static bool ReadVp8(string codec, ReadOnlySpan<byte> data, int frameLength) => codec switch
        {
            "vp8" when data.Length < Vp8FrameTag.HeaderBytes => throw new InvalidDataException("Truncated VP8 frame tag."),
            "vp8" => Vp8FrameTag.Read(data, frameLength).ShowFrame,
            _ => throw new NotSupportedException("This Matroska codec does not expose invisible-picture semantics.")
        };

        private static bool IncludeMember(bool visible, bool member)
        {
            if (visible && member)
            {
                throw new NotSupportedException("A VP9 access unit must contain at most one visible picture with its presentation timestamp.");
            }
            return visible || member;
        }

        private static bool ValidateVisibility(bool invisible, bool visible)
        {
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
            await source.ReadRequiredAtAsync(end - 1, buffer[^1..], token).ConfigureAwait(false);
            int bytes = Vp9SuperframeIndex.GetIndexLength(buffer.Span[^1]);
            if (bytes == 0 || bytes > frame.Length)
            {
                return firstVisible;
            }
            Memory<byte> tail = buffer[^bytes..];
            await source.ReadRequiredAtAsync(end - bytes, tail[..^1], token).ConfigureAwait(false);
            int count = Vp9SuperframeIndex.Read(tail.Span, frame.Length, members);
            bool visible = firstVisible;
            for (int member = 1; member < count; member++)
            {
                int offset = members[member].Start.GetOffset(frame.Length);
                await source.ReadRequiredAtAsync(frame.Offset + offset, buffer[..1], token).ConfigureAwait(false);
                visible = IncludeMember(visible, Vp9FramePrefix.Read(buffer.Span[..1]).ShowFrame);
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
