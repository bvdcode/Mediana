// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal class H264Decoder(int streamIndex, H264Configuration initialConfiguration,
        MediaBufferAllocator allocator, H264DecoderOptions options, VideoColorDescription? colorDescription = null,
        VideoAspectRatioDescription? aspectRatioDescription = null, Action<string>? warningHandler = null)
        : IMediaCodec<MediaPacket, VideoFrame>, IVideoPresentationPrerollDecoder, IIndexedVideoOpeningDecoder, ILiveVideoRestart
    {
        private readonly H264Configuration startupConfiguration = initialConfiguration;
        private H264Configuration configuration = initialConfiguration;
        private H264ReferenceBuffer references = new();
        private H264AuxiliaryDecoder? auxiliary;
        private H264ColourPlaneDecoder? colourDecoder;
        private H264FrameQueue frames = new(allocator);
        private H264PictureOrderState order = new();
        private MediaTimestamp? presentationStart;
        private H264SequenceParameterSet? checkedBufferLevel;
        private bool reportedBufferLevel;
        private bool reportedSpsPadding;
        private bool reportedPpsPadding;
        private bool reportedCabacPadding;
        private bool reportedPictureTiming;
        private bool inputCompleted;
        private bool endStream;
        private bool faulted;
        private bool disposed;
        private int busy;

        public bool HasOneFramePerPacket { get; init; }

        int IIndexedVideoOpeningDecoder.OpeningLookaheadPackets => frames.HasReady ? 0 : frames.OpeningLookaheadPackets;

        void IIndexedVideoOpeningDecoder.ReleaseOpeningFrame() => frames.ReleaseOpeningFrame();

        public void SetPresentationStart(MediaTimestamp start)
        {
            start.TimeBase.Validate();
            Enter();
            try
            {
                EnsureAvailable();
                presentationStart = start;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public CodecInputStatus TrySend(MediaPacket input, CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureAvailable();
                ArgumentNullException.ThrowIfNull(input);
                cancellationToken.ThrowIfCancellationRequested();
                if (inputCompleted)
                {
                    throw new InvalidOperationException("H.264 input has already been completed.");
                }
                if (frames.HasReady)
                {
                    succeeded = true;
                    return CodecInputStatus.OutputRequired;
                }
                if (input.StreamIndex != streamIndex)
                {
                    throw new ArgumentException("The packet belongs to another stream.", nameof(input));
                }
                if (endStream)
                {
                    throw new InvalidDataException("The H.264 stream has already ended.");
                }
                H264AccessUnit unit = H264AccessUnitReader.Read(input.Data, configuration, options, cancellationToken);
                if (unit.Slices.Count != 0)
                {
                    DecodePicture(unit, input, cancellationToken);
                }
                if (unit.EndSequence)
                {
                    EndSequence();
                }
                cancellationToken.ThrowIfCancellationRequested();
                configuration = unit.Configuration;
                endStream = unit.EndStream;
                succeeded = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                Finish(succeeded);
            }
        }

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureAvailable();
                cancellationToken.ThrowIfCancellationRequested();
                VideoFrame? frame = frames.Receive();
                CodecOutput<VideoFrame> output = frame is not null ? CodecOutput<VideoFrame>.Available(frame)
                    : inputCompleted ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
                succeeded = true;
                return output;
            }
            finally
            {
                Finish(succeeded);
            }
        }

        public void CompleteInput()
        {
            Enter();
            bool succeeded = false;
            try
            {
                EnsureAvailable();
                CompleteDecodedInput();
                inputCompleted = true;
                succeeded = true;
            }
            finally
            {
                Finish(succeeded);
            }
        }

        public bool PrepareRestart(MediaPacket packet, CancellationToken cancellationToken)
        {
            Enter();
            try
            {
                EnsureAvailable();
                if (packet.StreamIndex != streamIndex)
                {
                    throw new ArgumentException("The packet belongs to another stream.", nameof(packet));
                }
                H264AccessUnit unit = H264AccessUnitReader.Read(packet.Data, configuration, options, cancellationToken);
                if (unit.Slices.Count != 0 && H264Nal.Type(unit.Slices[0].Span) == 5) { return true; }
                configuration = unit.Configuration;
                return false;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Reset() => Reset(true);
        public void ResetPictures() => Reset(false);

        private void Reset(bool resetConfiguration)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ResetDecodedState();
                if (resetConfiguration) { configuration = startupConfiguration; }
                presentationStart = null;
                inputCompleted = false;
                endStream = false;
                faulted = false;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                if (!disposed)
                {
                    disposed = true;
                    DisposeDecodedState();
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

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
            // The shared allocation can be published only once the optional alpha plane has been written.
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

        private void EndSequence()
        {
            frames.Drain();
            ReleaseDecodedState();
            references = new H264ReferenceBuffer();
            order = new H264PictureOrderState();
        }

        private void CompleteDecodedInput()
        {
            frames.Drain();
            ReleaseDecodedState();
        }

        private void ResetDecodedState()
        {
            frames.Dispose();
            ReleaseDecodedState();
            frames = new H264FrameQueue(allocator);
            references = new H264ReferenceBuffer();
            order = new H264PictureOrderState();
        }

        private void DisposeDecodedState()
        {
            frames.Dispose();
            ReleaseDecodedState();
        }

        private void ReleaseDecodedState()
        {
            references.Dispose();
            ReleaseAdditionalPlanes();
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

        private void EnsureAvailable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("H.264 decoding has failed; reset or dispose the decoder.");
            }
        }

        private void Finish(bool succeeded)
        {
            try
            {
                if (!succeeded)
                {
                    faulted = true;
                    DisposeDecodedState();
                }
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent decoder operations are not supported.");
            }
        }
    }
}
