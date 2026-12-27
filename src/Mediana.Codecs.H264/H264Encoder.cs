// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

using Mediana.Formats;

namespace Mediana.Codecs.H264
{
    /// <summary>Progressive AVC encoding with bounded reference storage. Supports Constrained Baseline CAVLC and Main or High CABAC.
    /// Borrows input frames; returns owned length-prefixed AVC packets. Calls and disposal must not overlap.</summary>
    public partial class H264Encoder : IIndependentVideoEncoder, IEncoderBitRateControl
    {
        private readonly MediaBufferAllocator allocator;
        private readonly H264EncoderOptions options;
        private readonly VideoFormat format;
        private readonly VideoColorInfo color;
        private readonly H264SequenceParameterSet sequence;
        private readonly H264PictureParameterSet parameters;
        private readonly H264LevelBudget levelBudget;
        private H264TemporalQuantization? temporalQuantization;
        private MediaPacket? pending;
        private MediaTimestamp? previousTimestamp;
        private MediaTimestamp? previousEnd;
        private MediaTimestamp? lastKeyFrame;
        private H264Picture? reference;
        private H264Picture? workspace;
        private H264MotionReference? motionReference;
        private H264StationaryHistory? stationary;
        private H264SourceLumaTrend? sourceTrend;
        private int frameNumber;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int idrId;
        private int busy;

        private H264Encoder(VideoFormat format, EncodedStreamInfo stream, H264SequenceParameterSet sequence, H264PictureParameterSet parameters,
            MediaBufferAllocator allocator, H264EncoderOptions options, int parameterSetBytes)
        {
            this.format = format;
            color = format.GetColorInterpretation();
            Stream = stream;
            DecodeTimeLead = GetDecodeTimeLead(options.BidirectionalPrediction, stream.TimeBase);
            this.sequence = sequence;
            this.parameters = parameters;
            this.allocator = allocator;
            this.options = options;
            levelBudget = new(stream.TimeBase, sequence.WidthInMbs * sequence.HeightInMapUnits, parameterSetBytes);
            rateController = options.RateControl is H264RateControlOptions rate ? new(rate, stream.TimeBase, options.Quantizer) : null;
        }

        public EncodedStreamInfo Stream { get; }

        /// <summary>Duration subtracted from the decode timeline to allow reordered pictures without changing presentation times.</summary>
        public MediaDuration DecodeTimeLead { get; }

        TimeSpan IIndependentVideoEncoder.GroupInterval =>
            options.EntropyCoding == H264EntropyCoding.Cabac &&
            options.MacroblockAnalysis == H264MacroblockAnalysis.Fast && rateController is null
                ? options.KeyFrameInterval : TimeSpan.Zero;

        int IIndependentVideoEncoder.MinimumBufferedFrames => (options.TemporalQuantization ? H264TemporalQuantization.Capacity : 1) +
            (options.BidirectionalPrediction is null ? 0 : 1);

        void IIndependentVideoEncoder.StartGroup(long index)
        {
            EnsureAvailable();
            if (previousTimestamp is not null || completed)
            {
                throw new InvalidOperationException("An independent H.264 group requires a fresh encoder.");
            }
            idrId = (int)(index & 1);
        }

        bool IIndependentVideoEncoder.StartsGroup(MediaTimestamp timestamp, MediaTimestamp groupStart) =>
            StartsGroup(timestamp, groupStart);

        void IIndependentVideoEncoder.ValidatePacket(MediaPacket packet)
        {
            MediaTimestamp timestamp = packet.DecodeTime!.Value;
            if (previousEnd is MediaTimestamp end && timestamp.CompareTo(end) < 0)
            {
                throw new InvalidDataException("H.264 input timestamps must not overlap the preceding frame.");
            }
            ValidateFrameRate(timestamp);
            MediaDuration duration = packet.Duration!.Value;
            long durationTicks = DurationTicks(duration);
            MediaTimestamp endTime = new(checked(timestamp.Value + durationTicks), Stream.TimeBase);
            levelBudget.Commit(timestamp.Value, packet.IsKeyFrame == true, packet.Data.Length);
            previousTimestamp = timestamp;
            previousEnd = endTime;
        }

        public static H264Encoder Create(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator,
            H264EncoderOptions? options = null, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            timeBase.Validate();
            options ??= new();
            options.Validate();
            byte[] configuration = H264EncoderConfiguration.Create(format, allocator, options, out int parameterSetBytes);
            H264Configuration parsed = H264Configuration.Parse(configuration);
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Video, "h264", StreamFormats.Avc, timeBase, configuration, VideoDisplayMatrix.Identity) { VideoFormat = format };
            return new(format, stream, parsed.Sequences[0], parsed.Pictures[0], allocator, options, parameterSetBytes);
        }

        public CodecInputStatus TrySend(VideoFrame input, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureAvailable();
                ArgumentNullException.ThrowIfNull(input);
                cancellationToken.ThrowIfCancellationRequested();
                if (completed)
                {
                    throw new InvalidOperationException("H.264 encoder input has already been completed.");
                }
                if (pending is not null)
                {
                    return CodecInputStatus.OutputRequired;
                }
                MediaTimestamp timestamp = ValidateFrame(input);
                long durationTicks = DurationTicks(input.Duration!.Value);
                MediaTimestamp endTime = new(checked(timestamp.Value + durationTicks), Stream.TimeBase);
                SubmitInput(input, timestamp, durationTicks, cancellationToken);
                previousTimestamp = timestamp;
                previousEnd = endTime;
                return CodecInputStatus.Accepted;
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

        private void SubmitInput(VideoFrame input, MediaTimestamp timestamp, long durationTicks, CancellationToken cancellationToken)
        {
            if (!options.TemporalQuantization)
            {
                SubmitPicture(input, timestamp, durationTicks, RequiresKeyFrame(timestamp), options.Quantizer, [], cancellationToken);
                return;
            }

            temporalQuantization ??= new(sequence.WidthInMbs, sequence.HeightInMapUnits, allocator);
            temporalQuantization.Add(input, cancellationToken);
            if (temporalQuantization.Count == H264TemporalQuantization.Capacity)
            {
                EncodePrepared(temporalQuantization, cancellationToken);
            }
        }

        private long DurationTicks(MediaDuration duration) => new MediaTimestamp(duration.Value, duration.TimeBase)
            .Rescale(Stream.TimeBase, TimestampRounding.TowardZero).Value;

        private void EncodePrepared(H264TemporalQuantization window, CancellationToken cancellationToken)
        {
            MediaTimestamp timestamp = window.OpeningTime.Rescale(Stream.TimeBase, TimestampRounding.TowardZero);
            bool keyFrame = RequiresKeyFrame(timestamp);
            ReadOnlySpan<sbyte> offsets = !keyFrame && IsQueuedBidirectionalPicture(window, timestamp)
                ? [] : window.SelectOffsets(keyFrame ? timestamp : lastKeyFrame!.Value, options.KeyFrameInterval, cancellationToken);
            int quantizer = keyFrame ? H264TemporalQuantization.KeyFrameQuantizer(options.Quantizer) : options.Quantizer;
            using VideoFrame frame = window.Take();
            SubmitPicture(frame, timestamp, DurationTicks(frame.Duration!.Value), keyFrame, quantizer, offsets, cancellationToken);
        }

        private void EncodePicture(VideoFrame input, MediaTimestamp timestamp, long durationTicks, bool keyFrame, int sliceQuantizer,
            ReadOnlySpan<sbyte> offsets, CancellationToken cancellationToken, MediaTimestamp decodeTime, int? pictureOrder = null)
        {
            int number = keyFrame ? 0 : (frameNumber + 1) & 15;
            int levelBytes = levelBudget.MaximumPacketBytes(decodeTime.Value, keyFrame);
            if (levelBytes < 8)
            {
                throw new NotSupportedException("The H.264 level 4.1 access-unit or coded-picture buffer budget cannot fit the picture.");
            }
            H264FrameRateBudget requested = rateController?.Prepare(timestamp, durationTicks, keyFrame) ?? new(options.MaximumPacketBytes, sliceQuantizer);
            H264FrameRateBudget budget = new(Math.Min(requested.MaximumBytes, levelBytes), requested.Quantizer);
            bool requireIntegerGain = false;
            if (options.MotionSearchRange != 0 && H264LumaPredictionOffset.IsEnabled(options))
            {
                sourceTrend ??= new();
                requireIntegerGain = sourceTrend.Observe(input, keyFrame, cancellationToken);
            }
            if (!keyFrame && options.MotionSearchRange != 0)
            {
                motionReference ??= new(reference!, options.MotionSearchRange, allocator,
                    options.ParallelSliceEncoding && sequence.HeightInMapUnits > 1, options.IntegerMotionSearch);
                motionReference.Prepare(reference!, cancellationToken);
                motionReference.RequireIntegerGain = requireIntegerGain;
            }
            if (!keyFrame && options.EntropyCoding == H264EntropyCoding.Cabac &&
                options.MacroblockAnalysis == H264MacroblockAnalysis.Fast && !options.UsesReconstructedSkipReference && rateController is null)
            {
                stationary ??= new(sequence.WidthInMbs, sequence.HeightInMapUnits, allocator);
            }
            using H264EncodedPicture encoded = H264PictureEncoder.Encode(input, sequence, parameters, reference, keyFrame, number, idrId,
                allocator, options, budget, ref workspace, cancellationToken, motionReference, keyFrame ? null : stationary, offsets, pictureOrder);
            if (keyFrame) { stationary?.Reset(); }
            levelBudget.Commit(decodeTime.Value, keyFrame, encoded.Data.Memory.Length);
            AppendPacket(new MediaPacket(Stream.StreamIndex, encoded.Data, timestamp, decodeTime, input.Duration, isKeyFrame: keyFrame));
            rateController?.Commit(timestamp, encoded.Quantizer, encoded.Data.Memory.Length, keyFrame);
            frameNumber = number;
            if (keyFrame)
            {
                lastKeyFrame = timestamp;
                idrId ^= 1;
            }
            if (options.KeyFrameInterval > TimeSpan.Zero)
            {
                H264Picture? previousReference = reference;
                reference = encoded.TakeReference();
                workspace = previousReference;
            }
            else
            {
                workspace = encoded.TakeReference();
            }
        }

    }
}
