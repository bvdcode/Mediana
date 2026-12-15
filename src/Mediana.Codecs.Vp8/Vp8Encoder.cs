// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Vp8
{
    /// <summary>A single-consumer VP8 encoder. Each accepted picture produces one visible packet without reordering.</summary>
    public class Vp8Encoder : IMediaEncoder<VideoFrame>
    {
        private readonly VideoFormat format;
        private readonly MediaBufferAllocator allocator;
        private readonly int interval;
        private readonly Vp8PictureLayout layout;
        private readonly Vp8FrameEncoder encoder;
        private WritableMediaBuffer? reference;
        private WritableMediaBuffer? scratch;
        private WritableMediaBuffer? current;
        private MediaPacket? pending;
        private int age;
        private byte skipProbability;
        private bool complete;
        private bool disposed;

        internal Vp8Encoder(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex, int quantizer, int interval)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(quantizer);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizer, 127);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval);
            Vp8FrameWriter.ValidateDimensions(format.Width, format.Height);
            if (format.ScanMode != VideoScanMode.Progressive || format.PixelFormat != VideoPixelFormat.Yuv420P8)
            {
                throw new NotSupportedException("VP8 encoding requires progressive 8-bit planar YUV 4:2:0.");
            }
            this.format = format;
            this.allocator = allocator;
            this.interval = interval;
            layout = new(format.Width, format.Height);
            encoder = new(layout, quantizer);
            Stream = new(streamIndex, MediaKind.Video, "vp8", StreamFormats.Vp8, timeBase,
                displayMatrix: VideoDisplayMatrix.Identity, colorDescription: format.ColorDescription,
                aspectRatioDescription: format.SampleAspectRatio is SampleAspectRatio aspect ? new(aspect) : null)
            {
                VideoFormat = format
            };
        }

        public EncodedStreamInfo Stream { get; }

        /// <summary>Make the next accepted frame independently decodable and restart the interval there.</summary>
        public void RequestKeyFrame()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            age = 0;
        }

        public CodecInputStatus TrySend(VideoFrame input, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(input);
            cancellationToken.ThrowIfCancellationRequested();
            if (complete)
            {
                throw new InvalidOperationException("VP8 input has already ended.");
            }
            if (pending is not null)
            {
                return CodecInputStatus.OutputRequired;
            }
            if (input.Format.Width != format.Width || input.Format.Height != format.Height ||
                input.Format.PixelFormat != format.PixelFormat || input.Format.ScanMode != format.ScanMode ||
                input.Format.SampleAspectRatio != format.SampleAspectRatio ||
                input.Format.GetColorInterpretation() != format.GetColorInterpretation())
            {
                throw new ArgumentException("The picture format differs from the VP8 stream declaration.", nameof(input));
            }

            bool keyFrame = age == 0 || age == interval;
            using Vp8FrameWriter writer = new(layout.Width, layout.Height, keyFrame, allocator);
            scratch ??= allocator.Allocate(encoder.ScratchBytes);
            current ??= allocator.Allocate(layout.ColorBytes);
            ReadOnlySpan<byte> previous = keyFrame ? [] : reference!.Span;
            byte probability = encoder.Encode(input, writer, scratch.Span, current.Span, previous,
                keyFrame ? (byte)240 : skipProbability, cancellationToken);
            using WritableMediaBuffer storage = allocator.Allocate(writer.Length);
            writer.CopyTo(storage.Span);
            using MediaBuffer encoded = storage.Publish();
            pending = new(Stream.StreamIndex, encoded, input.Timestamp, input.Timestamp, input.Duration, keyFrame);
            if (interval > 1)
            {
                (reference, current) = (current, reference);
            }
            skipProbability = keyFrame ? (byte)128 : probability;
            age = keyFrame ? 1 : age + 1;
            return CodecInputStatus.Accepted;
        }

        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (pending is null)
            {
                return complete ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
            }
            MediaPacket packet = pending;
            pending = null;
            return CodecOutput<MediaPacket>.Available(packet);
        }

        public void CompleteInput()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            complete = true;
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Release();
            age = 0;
            complete = false;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            Release();
            GC.SuppressFinalize(this);
        }

        private void Release()
        {
            pending?.Dispose();
            pending = null;
            reference?.Dispose();
            reference = null;
            current?.Dispose();
            current = null;
            scratch?.Dispose();
            scratch = null;
        }
    }
}
