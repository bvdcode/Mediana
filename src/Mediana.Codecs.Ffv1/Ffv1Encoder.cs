// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Ffv1
{
    internal class Ffv1Encoder : IMediaEncoder<VideoFrame>
    {
        private readonly VideoFormat inputFormat;
        private readonly VideoColorInfo color;
        private readonly MediaBufferAllocator allocator;
        private readonly Ffv1EncodingConfiguration encoding;
        private int preferredCapacity;
        private MediaPacket? pending;
        private bool complete;
        private bool disposed;

        internal Ffv1Encoder(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            timeBase.Validate();
            if (format.ScanMode != VideoScanMode.Progressive)
            {
                throw new NotSupportedException("FFV1 encoding requires progressive pictures.");
            }
            inputFormat = format;
            color = format.GetColorInterpretation();
            this.allocator = allocator;
            encoding = new(format);
            preferredCapacity = (int)Math.Clamp((long)format.Width * format.Height / 2, 256, 1024 * 1024);
            byte[] record = encoding.WriteRecord(allocator);
            Stream = new(streamIndex, MediaKind.Video, Ffv1StreamConfiguration.CodecId, StreamFormats.Ffv1, timeBase,
                Ffv1StreamConfiguration.Write(format.Width, format.Height, record), VideoDisplayMatrix.Identity,
                colorDescription: format.ColorDescription,
                aspectRatioDescription: format.SampleAspectRatio is SampleAspectRatio ratio ? new(ratio) : null)
            {
                VideoFormat = format
            };
        }

        public EncodedStreamInfo Stream { get; }

        public CodecInputStatus TrySend(VideoFrame input, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(input);
            cancellationToken.ThrowIfCancellationRequested();
            if (complete)
            {
                throw new InvalidOperationException("FFV1 input has already ended.");
            }
            if (pending is not null)
            {
                return CodecInputStatus.OutputRequired;
            }
            VideoFormat format = input.Format;
            if (format.Width != inputFormat.Width || format.Height != inputFormat.Height || format.PixelFormat != inputFormat.PixelFormat ||
                format.ScanMode != inputFormat.ScanMode || format.SampleAspectRatio != inputFormat.SampleAspectRatio ||
                format.GetColorInterpretation() != color)
            {
                throw new ArgumentException("The picture format differs from the FFV1 stream declaration.", nameof(input));
            }

            using MediaBufferBuilder output = new(allocator);
            int modelBytes = Ffv1EncodingConfiguration.Quantizer.StateSize(rice: false);
            using WritableMediaBuffer states = allocator.Allocate(checked(modelBytes * 2));
            for (int row = 0; row < encoding.Rows; row++)
            {
                for (int column = 0; column < encoding.Columns; column++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Ffv1SliceEncoder.Encode(input, encoding, column, row, output, preferredCapacity, states.Span, cancellationToken);
                }
            }
            using MediaBuffer frame = output.Publish();
            pending = new(Stream.StreamIndex, frame, input.Timestamp, input.Timestamp, input.Duration, isKeyFrame: true);
            preferredCapacity = (int)Math.Min(int.MaxValue, (long)frame.Memory.Length * 9 / 8);
            return CodecInputStatus.Accepted;
        }

        public CodecOutput<MediaPacket> Receive(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (pending is not null)
            {
                MediaPacket packet = pending;
                pending = null;
                return CodecOutput<MediaPacket>.Available(packet);
            }
            return complete ? CodecOutput<MediaPacket>.EndOfStream : CodecOutput<MediaPacket>.InputRequired;
        }

        public void CompleteInput()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            complete = true;
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            complete = false;
            ReleasePending();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            ReleasePending();
            GC.SuppressFinalize(this);
        }

        private void ReleasePending()
        {
            MediaPacket? packet = pending;
            pending = null;
            packet?.Dispose();
        }
    }
}
