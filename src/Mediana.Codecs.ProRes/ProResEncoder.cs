// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.ProRes
{
    internal class ProResEncoder : IMediaEncoder<VideoFrame>
    {
        private readonly VideoFormat inputFormat;
        private readonly VideoColorInfo color;
        private readonly MediaBufferAllocator allocator;
        private readonly ProResFrameEncoding encoding;
        private MediaPacket? pending;
        private bool complete;
        private bool disposed;

        internal ProResEncoder(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex, int quantizationIndex)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(format);
            timeBase.Validate();
            ArgumentOutOfRangeException.ThrowIfLessThan(quantizationIndex, 1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizationIndex, 224);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(format.Width, ushort.MaxValue);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(format.Height, ushort.MaxValue);
            color = format.GetColorInterpretation();
            if (format.PixelFormat != VideoPixelFormat.Yuv422P10 || format.ScanMode != VideoScanMode.Progressive ||
                color.Range != ColorRange.Limited || color.ChromaLocation != ChromaLocation.Left)
            {
                throw new NotSupportedException("ProRes 422 encoding requires progressive limited-range YUV422P10 with left chroma samples.");
            }
            if (color.Matrix == MatrixCoefficients.Rgb)
            {
                throw new NotSupportedException("ProRes 422 requires a color-difference matrix.");
            }
            inputFormat = format;
            this.allocator = allocator;
            encoding = new(format, color, quantizationIndex);
            Stream = new(streamIndex, MediaKind.Video, ProResFrameHeader.CodecId, StreamFormats.ProRes, timeBase,
                displayMatrix: VideoDisplayMatrix.Identity)
            {
                CodecFourCc = ProResFrameHeader.StandardFourCc,
                VideoFormat = new(format.Width, format.Height, format.PixelFormat, color, format.SampleAspectRatio)
            };
        }

        public EncodedStreamInfo Stream { get; }

        public CodecInputStatus TrySend(VideoFrame input, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(input);
            cancellationToken.ThrowIfCancellationRequested();
            if (complete) { throw new InvalidOperationException("ProRes input has already ended."); }
            if (pending is not null) { return CodecInputStatus.OutputRequired; }
            VideoFormat format = input.Format;
            if (format.Width != inputFormat.Width || format.Height != inputFormat.Height || format.PixelFormat != inputFormat.PixelFormat ||
                format.ScanMode != inputFormat.ScanMode || format.SampleAspectRatio != inputFormat.SampleAspectRatio ||
                format.GetColorInterpretation() != color)
            {
                throw new ArgumentException("The picture format differs from the ProRes stream declaration.", nameof(input));
            }
            using MediaBuffer picture = encoding.Encode(input, allocator, cancellationToken);
            pending = new(Stream.StreamIndex, picture, input.Timestamp, input.Timestamp, input.Duration, isKeyFrame: true);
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
        }

        public void Reset()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            complete = false;
            ReleasePending();
        }

        public void Dispose()
        {
            if (disposed) { return; }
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
