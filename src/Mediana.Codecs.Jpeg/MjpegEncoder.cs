// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Codecs.Jpeg
{
    internal class MjpegEncoder : IMediaEncoder<VideoFrame>
    {
        private readonly VideoFormat inputFormat;
        private readonly JpegEncodingOptions settings;
        private readonly MediaBufferAllocator allocator;
        private JpegFrameEncoding? encoding;
        private MediaPacket? pending;
        private int capacity = JpegFrameEncoding.BatchCapacity;
        private bool complete;
        private bool disposed;

        internal MjpegEncoder(VideoFormat format, TimeBase timeBase, int streamIndex, JpegEncodingOptions settings,
            MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            if (format.ScanMode != VideoScanMode.Progressive)
            {
                throw new NotSupportedException("Motion JPEG encoding requires progressive pictures.");
            }
            _ = JpegFrameEncoding.ValidateInput(format, settings);
            inputFormat = format;
            this.settings = settings;
            this.allocator = allocator;
            Stream = new(streamIndex, MediaKind.Video, "mjpeg", StreamFormats.Mjpeg, timeBase,
                displayMatrix: VideoDisplayMatrix.Identity)
            {
                VideoFormat = new(format.Width, format.Height, JpegFrameEncoding.NativeLayout(settings.ChromaSampling),
                    JpegFrameEncoding.NativeColor(settings.ChromaSampling), format.SampleAspectRatio)
            };
        }

        public EncodedStreamInfo Stream { get; }

        public CodecInputStatus TrySend(VideoFrame input, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(input);
            cancellationToken.ThrowIfCancellationRequested();
            if (complete) { throw new InvalidOperationException("Motion JPEG input has already ended."); }
            if (pending is not null) { return CodecInputStatus.OutputRequired; }
            VideoFormat format = input.Format;
            if (format.Width != inputFormat.Width || format.Height != inputFormat.Height ||
                format.PixelFormat != inputFormat.PixelFormat || format.ScanMode != inputFormat.ScanMode ||
                format.SampleAspectRatio != inputFormat.SampleAspectRatio ||
                format.GetColorInterpretation() != inputFormat.GetColorInterpretation())
            {
                throw new ArgumentException("The picture format differs from the Motion JPEG stream declaration.", nameof(input));
            }
            encoding ??= new(inputFormat, settings, allocator);
            encoding.StartFrame();
            using MediaBufferBuilder payload = new(allocator);
            while (encoding.TryEncodeBatch(input, cancellationToken, out ReadOnlyMemory<byte> batch))
            {
                batch.Span.CopyTo(payload.Append(batch.Length, capacity));
            }
            int nextCapacity = Math.Max(JpegFrameEncoding.BatchCapacity, payload.Length);
            using MediaBuffer picture = payload.Publish();
            pending = new(Stream.StreamIndex, picture, input.Timestamp, input.Timestamp, input.Duration, isKeyFrame: true);
            capacity = nextCapacity;
            return CodecInputStatus.Accepted;
        }

        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (pending is MediaPacket packet)
            {
                pending = null;
                return CodecOutput<MediaPacket>.Available(packet);
            }
            return complete ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
        }

        public void CompleteInput()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            complete = true;
            ReleaseEncoding();
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            complete = false;
            capacity = JpegFrameEncoding.BatchCapacity;
            try { ReleasePending(); }
            finally { ReleaseEncoding(); }
        }

        public void Dispose()
        {
            if (disposed) { return; }
            disposed = true;
            try { ReleasePending(); }
            finally { ReleaseEncoding(); }
            GC.SuppressFinalize(this);
        }

        private void ReleasePending()
        {
            MediaPacket? packet = pending;
            pending = null;
            packet?.Dispose();
        }

        private void ReleaseEncoding()
        {
            JpegFrameEncoding? current = encoding;
            encoding = null;
            current?.Dispose();
        }
    }
}
