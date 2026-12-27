// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal partial class H264Decoder
    {
        private void DecodePicture(H264AccessUnit unit, MediaPacket packet, CancellationToken cancellationToken)
        {
            IReadOnlyList<H264SliceRegion> slices = H264SliceHeaders.Read(unit, options, cancellationToken,
                out H264ColourPlaneSlices? colourPlanes);
            H264SliceHeader header = slices[0].Header;
            H264SequenceExtension? extension = H264AuxiliaryDecoder.GetExtension(unit, header);
            string? reason = H264Support.GetUnsupportedReason(unit.Configuration, options.ValidationMode);
            foreach (H264SliceRegion slice in slices)
            {
                reason ??= H264Support.GetUnsupportedReason(slice.Header);
            }
            if (reason is not null)
            {
                throw new NotSupportedException(reason);
            }
            if (warningHandler is not null && unit.Configuration.RecoveredSpsZeroPadding && !reportedSpsPadding)
            {
                warningHandler(H264SequenceParser.PaddingWarning);
                reportedSpsPadding = true;
            }
            if (warningHandler is not null && unit.Configuration.RecoveredPpsZeroPadding && !reportedPpsPadding)
            {
                warningHandler(H264PictureParser.PaddingWarning);
                reportedPpsPadding = true;
            }
            ReportUnderstatedBufferLevel(header.Sequence);
            H264PictureOrderState nextOrder = order.Advance(header, out H264FrameNumberGap gap);
            if (gap.Count != 0)
            {
                references.AddNonExistingFrames(header, gap, cancellationToken);
            }
            H264PictureTiming? timing = H264SeiReader.ReadPictureTiming(unit.PictureTimingNal.Span, header.Sequence.Vui, cancellationToken);
            VideoFramePresentation presentation = H264Presentation.Create(header, nextOrder.Current, timing,
                options.IgnoreInconsistentPictureTiming, out bool ignoredTiming);
            if (ignoredTiming && !reportedPictureTiming)
            {
                warningHandler?.Invoke("Ignored an inconsistent H.264 picture-timing display hint; presentation follows the coded picture structure and field order.");
                reportedPictureTiming = true;
            }
            if (extension is null && colourPlanes is null && IsDiscardablePreroll(header, packet, presentation))
            {
                foreach (H264SliceRegion slice in slices)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _ = H264MultiSliceDecoder.GetReferences(references, slice.Header, nextOrder.Current);
                }
                references.DiscardNonReferenceFrame(header);
                frames.AddDiscarded(nextOrder.Current, header, cancellationToken);
                order = nextOrder;
                return;
            }
            H264Picture picture = H264MultiSliceDecoder.Decode(slices, references, nextOrder.Current, allocator,
                options.ValidationMode.AllowsRecovery(), cancellationToken, out bool recoveredPadding, extension?.BitDepth ?? 0);
            VideoFrame? frame = null;
            bool stored = false;
            bool queued = false;
            try
            {
                recoveredPadding |= DecodeAdditionalPlanes(unit, picture, header, colourPlanes, extension, nextOrder.Current,
                    gap, cancellationToken);
                if (recoveredPadding && !reportedCabacPadding)
                {
                    warningHandler?.Invoke("Ignored data after the H.264 CABAC slice terminator that does not form complete zero words.");
                    reportedCabacPadding = true;
                }
                frame = H264FramePublisher.Publish(picture, packet.PresentationTime, packet.Duration, cancellationToken,
                    colorDescription, aspectRatioDescription, presentation);
                cancellationToken.ThrowIfCancellationRequested();
                references.Store(picture, header, nextOrder.Current);
                stored = true;
                frames.Add(frame, nextOrder.Current, header, cancellationToken);
                queued = true;
                order = nextOrder;
            }
            finally
            {
                if (!stored)
                {
                    picture.Dispose();
                }
                if (!queued)
                {
                    frame?.Dispose();
                }
            }
        }

        private bool DecodeAdditionalPlanes(H264AccessUnit unit, H264Picture picture, H264SliceHeader header,
            H264ColourPlaneSlices? colourPlanes, H264SequenceExtension? extension, H264PictureOrder pictureOrder,
            H264FrameNumberGap gap, CancellationToken cancellationToken)
        {
            bool recovered = false;
            if (colourPlanes is not null)
            {
                colourDecoder ??= new H264ColourPlaneDecoder(allocator, options);
                recovered = colourDecoder.Decode(picture, colourPlanes, pictureOrder, gap, cancellationToken);
            }
            else if (colourDecoder is not null)
            {
                colourDecoder.Dispose();
                colourDecoder = null;
            }
            if (extension is not null)
            {
                auxiliary ??= new H264AuxiliaryDecoder(allocator, options);
                recovered |= auxiliary.Decode(unit, header, extension, picture, cancellationToken);
            }
            else if (auxiliary is not null)
            {
                auxiliary.Dispose();
                auxiliary = null;
            }
            if (colourPlanes is not null && colourDecoder is not null)
            {
                colourDecoder.Store(picture, colourPlanes, pictureOrder);
            }
            return recovered;
        }

        private void ReleaseAdditionalPlanes()
        {
            auxiliary?.Dispose();
            auxiliary = null;
            colourDecoder?.Dispose();
            colourDecoder = null;
        }

        private void ReportUnderstatedBufferLevel(H264SequenceParameterSet sequence)
        {
            if (warningHandler is null || reportedBufferLevel || ReferenceEquals(checkedBufferLevel, sequence))
            {
                return;
            }
            checkedBufferLevel = sequence;
            H264PictureBufferLimits limits = H264PictureBufferLimits.Read(sequence, options.ValidationMode);
            if (limits.ExceedsDeclaredLevel)
            {
                warningHandler($"H.264 level_idc {sequence.Level} understates the decoded picture buffer for the coded {sequence.CodedWidth}x{sequence.CodedHeight} picture. Decoding uses a buffer bound of {limits.DecodedFrames} frame(s) with a reorder depth of {limits.ReorderFrames}.");
                reportedBufferLevel = true;
            }
        }

        private bool IsDiscardablePreroll(H264SliceHeader header, MediaPacket packet, VideoFramePresentation presentation)
        {
            if (presentationStart is not MediaTimestamp boundary || header.ReferenceIndicator != 0 || header.Kind != H264SliceKind.B ||
                !header.Sequence.FrameMbsOnly || header.Structure != H264PictureStructure.Frame ||
                presentation.Unit != VideoPresentationUnit.Frame || packet.PresentationTime is not MediaTimestamp start ||
                packet.Duration is not MediaDuration duration || duration.Value <= 0 || start.CompareTo(boundary) >= 0)
            {
                return false;
            }
            MediaTimestamp length = new(duration.Value, duration.TimeBase);
            TimeBase clock = TimeBase.Common(start.ReduceClock().TimeBase, length.ReduceClock().TimeBase);
            MediaTimestamp end = new(checked(start.Rescale(clock, TimestampRounding.TowardZero).Value +
                length.Rescale(clock, TimestampRounding.TowardZero).Value), clock);
            return end.CompareTo(boundary) <= 0;
        }
    }
}
