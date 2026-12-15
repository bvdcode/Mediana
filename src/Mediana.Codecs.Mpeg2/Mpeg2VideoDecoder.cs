// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.Mpeg2
{
    internal class Mpeg2VideoDecoder(EncodedStreamInfo stream, MediaBufferAllocator allocator, bool mpeg1, bool assumeNoBFrames)
        : IMediaCodec<MediaPacket, VideoFrame>
    {
        private Mpeg2Sequence? sequence;
        private VideoFrame? past;
        private VideoFrame? future;
        private VideoFrame? output;
        private Mpeg2PendingField? pendingField;
        private MediaTimestamp? nextTime = stream.PresentationOrigin;
        private bool referencePending;
        private bool complete;
        private bool restarting;
        private bool disposed;
        private bool faulted;

        private bool LowDelay => assumeNoBFrames || sequence?.LowDelay is true;
        private bool ReferenceReady => referencePending && (complete || LowDelay);

        public CodecInputStatus TrySend(MediaPacket input, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(input);
            RequireActive();
            cancellationToken.ThrowIfCancellationRequested();
            if (complete) { throw new InvalidOperationException("MPEG video input is complete."); }
            if (input.StreamIndex != stream.StreamIndex)
            {
                throw new InvalidDataException("The MPEG video picture belongs to another stream.");
            }
            if (output is not null || ReferenceReady)
            {
                return CodecInputStatus.OutputRequired;
            }
            if (restarting && !LowDelay && past is null && future?.Timestamp is MediaTimestamp reference &&
                input.PresentationTime is MediaTimestamp time && time.CompareTo(reference) < 0 &&
                Mpeg2StartCodes.IsBidirectionalPicture(input.Data.Span))
            {
                return CodecInputStatus.Accepted;
            }
            bool succeeded = false;
            try
            {
                VideoFrame? frame = DecodePicture(input, cancellationToken, out Mpeg2PictureKind kind);
                if (frame is not null)
                {
                    if (kind == Mpeg2PictureKind.Bidirectional)
                    {
                        using (frame) { Emit(frame); }
                    }
                    else
                    {
                        StoreReference(frame);
                    }
                }
                succeeded = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                if (!succeeded)
                {
                    faulted = true;
                    ReleasePictures();
                }
            }
        }

        private void StoreReference(VideoFrame frame)
        {
            past?.Dispose();
            past = future;
            future = frame;
            if (past is not null)
            {
                if (referencePending) { Emit(past); }
                restarting = false;
            }
            referencePending = true;
            if (LowDelay)
            {
                past?.Dispose();
                past = null;
                restarting = false;
            }
        }

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            RequireActive();
            cancellationToken.ThrowIfCancellationRequested();
            if (output is null && complete && pendingField is not null)
            {
                faulted = true;
                ReleasePictures();
                throw new InvalidDataException("The MPEG-2 stream ends before the complementary field.");
            }
            if (output is null && ReferenceReady && future is VideoFrame reference)
            {
                Emit(reference);
                referencePending = false;
            }
            if (complete && !referencePending)
            {
                ReleaseReferences();
            }
            if (output is VideoFrame frame)
            {
                output = null;
                return CodecOutput<VideoFrame>.Available(frame);
            }
            return complete ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
        }

        public void CompleteInput()
        {
            RequireActive();
            complete = true;
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ReleasePictures();
            sequence = null;
            nextTime = stream.PresentationOrigin;
            complete = faulted = false;
            restarting = true;
        }

        public void Dispose()
        {
            ReleasePictures();
            disposed = true;
            GC.SuppressFinalize(this);
        }

        private void RequireActive()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("Reset is required after an MPEG video decoding error."); }
        }

        private void ReleasePictures()
        {
            output?.Dispose();
            output = null;
            ReleaseReferences();
            pendingField?.Surface.Dispose();
            pendingField = null;
        }

        private void ReleaseReferences()
        {
            past?.Dispose();
            future?.Dispose();
            past = future = null;
            referencePending = false;
        }

        private VideoFrame? DecodePicture(MediaPacket packet, CancellationToken token, out Mpeg2PictureKind kind)
        {
            Mpeg2StartCodes units = new(packet.Data.Span);
            Mpeg2PictureHeader? picture = null;
            Mpeg2PendingField? firstField = pendingField;
            WritableMediaBuffer? surface = firstField?.Surface;
            pendingField = null;
            int nextMacroblock = 0;
            try
            {
                while (units.TryRead(out byte code, out ReadOnlySpan<byte> payload))
                {
                    token.ThrowIfCancellationRequested();
                    switch (code)
                    {
                        case 0xb3 when picture is null:
                            if (firstField is not null) { throw new InvalidDataException("An MPEG-2 sequence begins between paired fields."); }
                            sequence = Mpeg2Sequence.Read(payload, mpeg1);
                            break;
                        case 0xb8 when picture is null && firstField is not null:
                            throw new InvalidDataException("An MPEG-2 GOP begins between paired fields.");
                        case 0x00 when picture is null:
                            picture = Mpeg2PictureHeader.Read(payload, mpeg1);
                            if (LowDelay && picture.Kind == Mpeg2PictureKind.Bidirectional)
                            {
                                throw new InvalidDataException("A low-delay MPEG video stream cannot contain B pictures.");
                            }
                            break;
                        case 0xb5 when !mpeg1 && nextMacroblock == 0:
                            ReadExtension(payload, picture);
                            break;
                        case >= 0x01 and <= 0xaf:
                            Mpeg2Sequence configuration = RequireSequence();
                            if (picture is null || (!mpeg1 && !picture.HasCodingExtension))
                            {
                                throw new InvalidDataException("The MPEG video slice has no complete picture header.");
                            }
                            if (nextMacroblock == 0 && firstField is not null)
                            {
                                ValidatePair(firstField.Picture, picture, configuration.LowDelay);
                            }
                            surface ??= allocator.Allocate(configuration.SurfaceBytes);
                            nextMacroblock = ReadSlice(configuration, picture, surface, firstField is not null, code, payload, nextMacroblock, token);
                            break;
                    }
                }

                Mpeg2Sequence decoded = RequireSequence();
                if (picture is null || surface is null || nextMacroblock != decoded.Columns * decoded.PictureRows(picture.Field is not null))
                {
                    throw new InvalidDataException("The MPEG-2 slices do not cover the entire picture.");
                }
                kind = picture.Kind;
                if (picture.Field is not null && firstField is null)
                {
                    pendingField = new(picture, surface, packet.PresentationTime);
                    surface = null;
                    return null;
                }
                using MediaBuffer pixels = surface.Publish();
                return PublishPicture(decoded, picture, pixels, firstField, packet.PresentationTime);
            }
            finally
            {
                surface?.Dispose();
            }
        }

        private int ReadSlice(Mpeg2Sequence configuration, Mpeg2PictureHeader picture, WritableMediaBuffer surface, bool secondField,
            byte code, ReadOnlySpan<byte> payload, int nextMacroblock, CancellationToken token)
        {
            VideoFrame? forward = picture.Kind switch
            {
                Mpeg2PictureKind.Intra => null,
                Mpeg2PictureKind.Predictive => future,
                Mpeg2PictureKind.Bidirectional => past,
                _ => throw new InvalidOperationException("Unexpected MPEG-2 picture type.")
            };
            VideoFrame? backward = picture.Kind == Mpeg2PictureKind.Bidirectional ? future : null;
            Mpeg2SliceDecoder slices = new(configuration, picture, surface.Span,
                ReferencePixels(forward, configuration), ReferencePixels(backward, configuration), secondField);
            return slices.Read(code, payload, nextMacroblock, token);
        }

        private static ReadOnlySpan<byte> ReferencePixels(VideoFrame? reference, Mpeg2Sequence configuration)
        {
            if (reference is null)
            {
                return [];
            }
            if (reference.Format.Width != configuration.Width || reference.Format.Height != configuration.Height ||
                reference.Format.PixelFormat != configuration.PixelFormat || reference.Data.Length != configuration.SurfaceBytes)
            {
                throw new InvalidDataException("The MPEG-2 reference picture layout changed.");
            }
            return reference.Data.Span;
        }

        private void ReadExtension(ReadOnlySpan<byte> payload, Mpeg2PictureHeader? picture)
        {
            Mpeg2BitReader bits = new(payload);
            switch (bits.Read(4))
            {
                case 1 when picture is null && sequence is not null:
                    sequence.ReadExtension(ref bits);
                    break;
                case 2 when picture is null:
                    RequireSequence().ReadDisplayExtension(ref bits);
                    break;
                case 3:
                    RequireSequence().Quantization.ReadExtension(ref bits);
                    break;
                case 5 or 9 or 10:
                    throw new NotSupportedException("MPEG-2 scalable video is not supported.");
                case 8 when picture is not null:
                    picture.ReadCodingExtension(ref bits, RequireSequence().Progressive);
                    break;
            }
        }

        private Mpeg2Sequence RequireSequence() => sequence is Mpeg2Sequence current && (mpeg1 || current.Extended)
            ? current : throw new InvalidDataException("The MPEG video picture has no complete sequence header.");

        private static void ValidatePair(Mpeg2PictureHeader first, Mpeg2PictureHeader second, bool lowDelay)
        {
            if (second.Field is null || first.Field == second.Field ||
                first.Kind != second.Kind && !(first.Kind == Mpeg2PictureKind.Intra && second.Kind == Mpeg2PictureKind.Predictive))
            {
                throw new InvalidDataException("The MPEG-2 field pair has incompatible picture types or parity.");
            }
            if (first.TemporalReference != second.TemporalReference)
            {
                if (lowDelay) { throw new NotSupportedException("MPEG-2 low-delay field pairs with variable display periods are not supported."); }
                throw new InvalidDataException("The MPEG-2 field pair has inconsistent temporal references.");
            }
        }

        private VideoFrame PublishPicture(Mpeg2Sequence sequence, Mpeg2PictureHeader picture, MediaBuffer pixels,
            Mpeg2PendingField? firstField, MediaTimestamp? timestamp)
        {
            VideoScanMode scanMode = picture.ScanMode;
            MediaDuration duration = sequence.FrameDuration;
            VideoFramePresentation? presentation = null;
            if (firstField is not null)
            {
                VideoFieldParity parity = firstField.Picture.Field!.Value;
                scanMode = parity switch
                {
                    VideoFieldParity.Top => VideoScanMode.TopFieldFirst,
                    VideoFieldParity.Bottom => VideoScanMode.BottomFieldFirst,
                    _ => throw new InvalidOperationException("Unexpected MPEG-2 field parity.")
                };
                presentation = VideoFramePresentation.Fields(parity, 2, VideoSourceScan.Interlaced);
                timestamp = firstField.Timestamp ?? StartOfFieldPair(timestamp, sequence.FieldClock);
            }
            else if (picture.RepeatFirstField)
            {
                if (sequence.Progressive)
                {
                    int count = picture.TopFieldFirst ? 3 : 2;
                    presentation = VideoFramePresentation.Frames(count, VideoSourceScan.Progressive);
                    duration = new(count, duration.TimeBase);
                }
                else
                {
                    VideoFieldParity parity = picture.TopFieldFirst ? VideoFieldParity.Top : VideoFieldParity.Bottom;
                    presentation = VideoFramePresentation.Fields(parity, 3, VideoSourceScan.Progressive);
                    duration = new(3, sequence.FieldClock);
                }
            }
            VideoFormat format = sequence.Format(stream, scanMode);
            return new(format, pixels, sequence.Planes(format), timestamp, duration, presentation);
        }

        private static MediaTimestamp? StartOfFieldPair(MediaTimestamp? second, TimeBase fieldClock)
        {
            if (second is not MediaTimestamp end) { return null; }
            TimeBase clock = TimeBase.Common(end.TimeBase, fieldClock);
            long field = new MediaTimestamp(1, fieldClock).Rescale(clock, TimestampRounding.TowardZero).Value;
            return new(checked(end.Rescale(clock, TimestampRounding.TowardZero).Value - field), clock);
        }

        private void Emit(VideoFrame frame)
        {
            MediaTimestamp? time = frame.Timestamp ?? nextTime;
            if (time is MediaTimestamp current && frame.Duration is MediaDuration duration)
            {
                TimeBase clock = TimeBase.Common(current.TimeBase, duration.TimeBase);
                long start = current.Rescale(clock, TimestampRounding.TowardZero).Value;
                long length = new MediaTimestamp(duration.Value, duration.TimeBase).Rescale(clock, TimestampRounding.TowardZero).Value;
                nextTime = new(checked(start + length), clock);
            }
            output = frame.WithTiming(time, frame.Duration);
        }
    }
}
