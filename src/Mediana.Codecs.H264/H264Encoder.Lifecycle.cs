// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    public partial class H264Encoder
    {
        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureAvailable();
                cancellationToken.ThrowIfCancellationRequested();
                if (pending is null && completed)
                {
                    DrainPictures(cancellationToken);
                }
                MediaPacket? packet = pending;
                pending = nextPacket;
                nextPacket = null;
                return packet is not null ? CodecOutput<MediaPacket>.Available(packet)
                    : completed ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
            }
            catch (Exception error)
            {
                Fault(error);
                throw;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public void CompleteInput()
        {
            Enter();
            try
            {
                EnsureAvailable();
                completed = true;
                if (heldPicture is null && (temporalQuantization is null or { Count: 0 }))
                {
                    ReleasePictures();
                }
            }
            catch (Exception error)
            {
                Fault(error);
                throw;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        public void Reset()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                faulted = true;
                ReleasePictures(discardPackets: true);
                previousTimestamp = null;
                previousEnd = null;
                lastKeyFrame = null;
                sourceTrend = null;
                frameNumber = 0;
                displayOrder = 0;
                idrId = 0;
                levelBudget.Reset();
                rateController?.Reset();
                completed = false;
                faulted = false;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }

        private bool RequiresKeyFrame(MediaTimestamp timestamp)
        {
            if (reference is null || lastKeyFrame is not MediaTimestamp keyFrame || options.KeyFrameInterval == TimeSpan.Zero)
            {
                return true;
            }
            return StartsGroup(timestamp, keyFrame);
        }

        private bool StartsGroup(MediaTimestamp timestamp, MediaTimestamp groupStart)
        {
            Int128 elapsed = (Int128)timestamp.Value - groupStart.Value;
            return elapsed * Stream.TimeBase.Numerator * TimeSpan.TicksPerSecond >=
                (Int128)options.KeyFrameInterval.Ticks * Stream.TimeBase.Denominator;
        }

        private MediaTimestamp ValidateFrame(VideoFrame input)
        {
            if (input.Format.Width != format.Width || input.Format.Height != format.Height ||
                input.Format.ScanMode != format.ScanMode || input.Format.PixelFormat != format.PixelFormat || input.Format.GetColorInterpretation() != color ||
                input.Format.SampleAspectRatio != format.SampleAspectRatio)
            {
                throw new NotSupportedException("The input frame differs from the H.264 encoder configuration.");
            }
            MediaTimestamp timestamp = input.Timestamp
                ?? throw new NotSupportedException("H.264 encoding requires input presentation timestamps.");
            MediaTimestamp exact = timestamp.Rescale(Stream.TimeBase, TimestampRounding.TowardZero);
            if (exact != timestamp || (previousEnd is MediaTimestamp end && timestamp.CompareTo(end) < 0))
            {
                throw new InvalidDataException("H.264 input timestamps must be exact in the stream clock and must not overlap the preceding frame.");
            }
            MediaDuration duration = input.Duration
                ?? throw new NotSupportedException("H.264 encoding requires input frame durations.");
            duration.TimeBase.Validate();
            MediaTimestamp durationTime = new(duration.Value, duration.TimeBase);
            if (durationTime.Rescale(Stream.TimeBase, TimestampRounding.TowardZero) != durationTime)
            {
                throw new InvalidDataException("H.264 input durations must be exact in the stream clock.");
            }
            if (duration.Value == 0)
            {
                throw new NotSupportedException("H.264 encoding requires positive input frame durations.");
            }
            ValidateFrameRate(exact);
            return exact;
        }

        private void ValidateFrameRate(MediaTimestamp timestamp)
        {
            if (previousTimestamp is MediaTimestamp previous)
            {
                Int128 elapsed = ((Int128)timestamp.Value - previous.Value) * Stream.TimeBase.Numerator;
                int macroblocks = sequence.WidthInMbs * sequence.HeightInMapUnits;
                if (!H264EncodingLevel.SupportsRate(macroblocks, Stream.TimeBase.Denominator, elapsed))
                {
                    throw new NotSupportedException("The H.264 frame rate exceeds level 4.1.");
                }
            }
        }

        private void EnsureAvailable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The H.264 encoder has failed and must be reset or disposed.");
            }
        }

        private void Fault(Exception error)
        {
            faulted = true;
            previousTimestamp = null;
            ReleasePictures(discardPackets: true, error);
        }

        private void ReleasePictures(bool discardPackets = false, Exception? failure = null)
        {
            IDisposable?[] resources = [
                discardPackets ? pending : null, discardPackets ? nextPacket : null,
                reference, workspace, motionReference, stationary, temporalQuantization, heldPicture, bidirectionalWorkspace
            ];
            if (discardPackets)
            {
                pending = null;
                nextPacket = null;
            }
            reference = null;
            workspace = null;
            motionReference = null;
            stationary = null;
            temporalQuantization = null;
            heldPicture = null;
            heldOffsets = null;
            heldOffsetCount = 0;
            bidirectionalWorkspace = null;
            MediaResourceCleanup.DisposeAll(resources.OfType<IDisposable>(), failure);
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent H.264 encoder operations are not supported.");
            }
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                previousTimestamp = null;
                ReleasePictures(discardPackets: true);
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
        }
    }
}
