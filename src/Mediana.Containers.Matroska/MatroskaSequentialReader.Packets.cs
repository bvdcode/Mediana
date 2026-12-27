// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Matroska
{
    public partial class MatroskaSequentialReader
    {
        private async ValueTask<MediaPacket?> ReadPacketCoreAsync(CancellationToken cancellationToken)
        {
            if (TryDequeuePrefetched(out MediaPacket? queued))
            {
                return queued;
            }
            if (ended)
            {
                return null;
            }

            faulted = true;
            if (current is null && !await StartNextBlockAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            MediaPacket packet = await ReadCurrentPacketAsync(cancellationToken).ConfigureAwait(false);
            if (++frameIndex == header.FrameCount)
            {
                input.Advance(blockBytes);
                current = null;
            }
            faulted = false;
            return packet;
        }

        private bool TryDequeuePrefetched(out MediaPacket? packet)
        {
            packet = null;
            if (prefetched is null || !prefetched.TryDequeue(out packet))
            {
                return false;
            }
            if (prefetched.Count == 0)
            {
                prefetched = null;
            }
            return true;
        }

        private async ValueTask<bool> StartNextBlockAsync(CancellationToken cancellationToken)
        {
            EbmlElement? child = await document.NextBlockAsync(cancellationToken).ConfigureAwait(false);
            if (child is not EbmlElement block)
            {
                CompleteInput();
                faulted = false;
                return false;
            }
            if (blockCount == options.MaxBlocks)
            {
                throw new NotSupportedException("Matroska exceeds the configured block count.");
            }
            blockCount++;
            await BeginBlockAsync(block, cancellationToken).ConfigureAwait(false);
            return true;
        }

        private void CompleteInput()
        {
            foreach (MatroskaSequentialTrack track in tracks)
            {
                track.Audio?.Complete();
            }
            rules.ReportWarnings();
            ended = true;
        }

        private async ValueTask<MediaPacket> ReadCurrentPacketAsync(CancellationToken cancellationToken)
        {
            MatroskaSequentialTrack active = current!;
            EncodedStreamInfo stream = active.Configuration.Stream;
            MatroskaFrameRange frame = header.FrameCount == 1 ? singleFrame : Blocks.GetFrame(frameIndex);
            int relative = checked((int)(frame.Offset - input.Position));
            MatroskaAudioFrameTiming? audio = null;
            if (active.Audio is MatroskaAudioTimingBuilder builder)
            {
                audio = lace.Count > 0 ? lace.Get(frameIndex) :
                    builder.ReadSingleFrame(input.Available.Span.Slice(relative, frame.Length));
                if (builder.Configuration.MpegAudioHeader.HasValue)
                {
                    active.ValidateMpegFrame(input.Available.Span.Slice(relative, frame.Length));
                }
            }
            else if (header.IsInvisible || MatroskaVideoVisibility.PrefixBytes(stream.CodecId) > 0)
            {
                MatroskaVideoVisibility.ReadBuffered(input.Available.Span.Slice(relative, frame.Length),
                    stream.CodecId, header.IsInvisible);
            }
            MatroskaPacketTiming timing = active.GetTiming(document.Timestamp, header, group, frameIndex, audio);
            int offset = input.Start + relative;
            EbmlElement? extra = !header.IsSimpleBlock && frameIndex == 0 ? group.Extensions.BlockAdditions : null;
            return extra.HasValue || audio is { DiscardedSamples: not 0 }
                ? await ReadWithSideDataAsync(active, offset, frame.Length, timing, extra, audio, cancellationToken).ConfigureAwait(false)
                : CreatePacket(stream.StreamIndex, offset, frame.Length, timing, null);
        }
    }
}
