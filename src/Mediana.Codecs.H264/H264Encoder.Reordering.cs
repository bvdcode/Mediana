// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    public partial class H264Encoder
    {
        private MediaPacket? nextPacket;
        private VideoFrame? heldPicture;
        private int heldQuantizer;
        private sbyte[]? heldOffsets;
        private int heldOffsetCount;
        private H264Picture? bidirectionalWorkspace;
        private int displayOrder;

        private static MediaDuration GetDecodeTimeLead(H264BidirectionalEncodingOptions? reordering, TimeBase clock)
        {
            if (reordering is null)
            {
                return new(0, clock);
            }
            MediaDuration maximum = reordering.MaximumFrameDuration;
            MediaTimestamp lead = new MediaTimestamp(maximum.Value, maximum.TimeBase).Rescale(clock, TimestampRounding.Floor);
            if (lead.Value == 0)
            {
                throw new ArgumentException("The H.264 reorder duration is smaller than one stream tick.", nameof(reordering));
            }
            return new(lead.Value, clock);
        }

        private void SubmitPicture(VideoFrame input, MediaTimestamp timestamp, long duration, bool keyFrame,
            int quantizer, ReadOnlySpan<sbyte> offsets, CancellationToken token)
        {
            if (options.BidirectionalPrediction is not H264BidirectionalEncodingOptions bidirectional)
            {
                EncodePicture(input, timestamp, duration, keyFrame, quantizer, offsets, token, timestamp);
                return;
            }
            if (heldPicture is VideoFrame candidate)
            {
                MediaTimestamp time = candidate.Timestamp!.Value.Rescale(Stream.TimeBase, TimestampRounding.TowardZero);
                long heldDuration = DurationTicks(candidate.Duration!.Value);
                if (!keyFrame && CanReorder(time, heldDuration, timestamp, duration))
                {
                    using (candidate)
                    {
                        heldPicture = null;
                        heldOffsetCount = 0;
                        EncodeAnchor(input, timestamp, duration, false, quantizer, offsets, token, time, 4);
                        int bQuantizer = Math.Clamp(heldQuantizer + bidirectional.QuantizerOffset, 0, 51);
                        EncodeBidirectional(candidate, time, timestamp, bQuantizer, token);
                    }
                    return;
                }
                FlushHeldPicture(token);
                EncodeAnchor(input, timestamp, duration, keyFrame, quantizer, offsets, token);
                return;
            }
            if (keyFrame || duration > DecodeTimeLead.Value)
            {
                EncodeAnchor(input, timestamp, duration, keyFrame, quantizer, offsets, token);
                return;
            }
            if (!offsets.IsEmpty)
            {
                heldOffsets ??= new sbyte[offsets.Length];
                offsets.CopyTo(heldOffsets);
            }
            heldOffsetCount = offsets.Length;
            heldPicture = input.Retain();
            heldQuantizer = quantizer;
        }

        private bool IsQueuedBidirectionalPicture(H264TemporalQuantization window, MediaTimestamp timestamp)
        {
            if (options.BidirectionalPrediction is null || heldPicture is not null || window.Count < 2)
            {
                return false;
            }
            VideoFrame next = window.Peek(1);
            MediaTimestamp time = next.Timestamp!.Value.Rescale(Stream.TimeBase, TimestampRounding.TowardZero);
            return !RequiresKeyFrame(time) &&
                CanReorder(timestamp, DurationTicks(window.Peek(0).Duration!.Value), time, DurationTicks(next.Duration!.Value));
        }

        private bool CanReorder(MediaTimestamp first, long firstDuration, MediaTimestamp second, long secondDuration) =>
            firstDuration == secondDuration && firstDuration <= DecodeTimeLead.Value &&
            checked(first.Value + firstDuration) == second.Value;

        private void EncodeAnchor(VideoFrame frame, MediaTimestamp timestamp, long duration, bool keyFrame, int quantizer,
            ReadOnlySpan<sbyte> offsets, CancellationToken token, MediaTimestamp? decodeTime = null, int orderStep = 2)
        {
            const int orderMask = (1 << H264EncoderConfiguration.BidirectionalPictureOrderBits) - 1;
            int order = keyFrame ? 0 : (displayOrder + orderStep) & orderMask;
            EncodePicture(frame, timestamp, duration, keyFrame, quantizer, offsets, token, WithDecodeLead(decodeTime ?? timestamp), order);
            displayOrder = order;
        }

        private void EncodeBidirectional(VideoFrame frame, MediaTimestamp timestamp, MediaTimestamp decodeTime, int quantizer,
            CancellationToken token)
        {
            if (bidirectionalWorkspace is null)
            {
                bidirectionalWorkspace = H264Picture.CreateForCoding(sequence, allocator, H264SliceKind.B);
            }
            else
            {
                bidirectionalWorkspace.ResetForBidirectionalEncoding();
            }
            decodeTime = WithDecodeLead(decodeTime);
            int maximum = Math.Min(options.MaximumPacketBytes, levelBudget.MaximumPacketBytes(decodeTime.Value, false));
            if (maximum < 8)
            {
                throw new NotSupportedException("The H.264 rate budget cannot fit a B picture.");
            }
            using MediaBuffer data = H264BidirectionalEncoder.Encode(frame, bidirectionalWorkspace, workspace!, reference!,
                (frameNumber + 1) & 15, displayOrder - 2, quantizer, allocator, options, maximum, token);
            levelBudget.Commit(decodeTime.Value, false, data.Memory.Length);
            AppendPacket(new MediaPacket(Stream.StreamIndex, data, timestamp, decodeTime, frame.Duration, isKeyFrame: false));
        }

        private MediaTimestamp WithDecodeLead(MediaTimestamp time) => new(checked(time.Value - DecodeTimeLead.Value), time.TimeBase);

        private void FlushHeldPicture(CancellationToken token)
        {
            if (heldPicture is not VideoFrame frame)
            {
                return;
            }
            using (frame)
            {
                heldPicture = null;
                MediaTimestamp time = frame.Timestamp!.Value.Rescale(Stream.TimeBase, TimestampRounding.TowardZero);
                EncodeAnchor(frame, time, DurationTicks(frame.Duration!.Value), false, heldQuantizer,
                    heldOffsets.AsSpan(0, heldOffsetCount), token);
                heldOffsetCount = 0;
            }
        }

        private void AppendPacket(MediaPacket packet)
        {
            if (pending is null)
            {
                pending = packet;
            }
            else if (nextPacket is null)
            {
                nextPacket = packet;
            }
            else
            {
                packet.Dispose();
                throw new InvalidOperationException("The H.264 encoder output queue is full.");
            }
        }

        private void DrainPictures(CancellationToken token)
        {
            while (pending is null && temporalQuantization is { Count: > 0 } window)
            {
                EncodePrepared(window, token);
            }
            if (pending is null)
            {
                FlushHeldPicture(token);
            }
            if (heldPicture is null && (temporalQuantization is null or { Count: 0 }))
            {
                ReleasePictures();
            }
        }

        private void ReleaseReorderedPictures()
        {
            heldPicture?.Dispose();
            heldPicture = null;
            heldOffsets = null;
            heldOffsetCount = 0;
            bidirectionalWorkspace?.Dispose();
            bidirectionalWorkspace = null;
        }
    }
}
