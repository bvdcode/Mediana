// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.Jpeg
{
    internal class MjpegDecoder(EncodedStreamInfo stream, MediaBufferAllocator allocator,
        JpegDecodeOptions options, Action<string>? warningHandler) : IIntraFrameVideoDecoder
    {
        private readonly JpegHuffmanTable?[] tables = new JpegHuffmanTable[8];
        private VideoFrame? output;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int busy;

        public CodecInputStatus TrySend(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            bool success = false;
            try
            {
                EnsureUsable();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                if (completed) { throw new InvalidOperationException("MJPEG input is complete."); }
                if (output is not null) { success = true; return CodecInputStatus.OutputRequired; }
                if (packet.StreamIndex != stream.StreamIndex)
                { throw new ArgumentException("The packet belongs to a different MJPEG stream.", nameof(packet)); }
                output = DecodePicture(packet, cancellationToken);
                success = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                if (!success) { faulted = true; output?.Dispose(); output = null; }
                Volatile.Write(ref busy, 0);
            }
        }

        private VideoFrame DecodePicture(MediaPacket packet, CancellationToken token)
        {
            if (Avi1JpegHeader.Read(packet.Data.Span) is Avi1JpegHeader header)
            {
                using Avi1MjpegPicture picture = Avi1MjpegPicture.Read(packet.Data, header, options, allocator, token);
                using JpegImage first = new(picture.First);
                using JpegImage? second = picture.Second is JpegDocument document ? new(document) : null;
                return CreateFrame(packet, first, second, token);
            }
            using JpegImage image = JpegDecoder.DecodeReducedComponents(packet.Data, allocator, 1, false, out _, options, token, tables);
            return CreateFrame(packet, image, null, token);
        }

        private VideoFrame CreateFrame(MediaPacket packet, JpegImage first, JpegImage? second, CancellationToken token)
        {
            if (first.ComponentCount is not (1 or 3))
            {
                throw new NotSupportedException("MJPEG requires grayscale or three-component JPEG pictures.");
            }
            JpegColorSpace space = first.GetComponentColorSpace();
            VideoColorInfo color = new(Matrix: space == JpegColorSpace.Rgb ? MatrixCoefficients.Rgb : MatrixCoefficients.Bt601,
                Range: ColorRange.Full, ChromaLocation: ChromaLocation.Center);
            color = stream.ColorDescription?.Resolve(color) ?? color;
            if ((space == JpegColorSpace.YCbCr && color.Matrix != MatrixCoefficients.Bt601) || color.Range != ColorRange.Full)
            {
                throw new NotSupportedException("This MJPEG component color matrix or range requires native component conversion.");
            }
            VideoScanMode scan = VideoScanMode.Progressive;
            if (second is not null)
            {
                if (space != second.GetComponentColorSpace())
                {
                    throw new InvalidDataException("The AVI1 Motion JPEG fields have different color interpretations.");
                }
                scan = stream.VideoFormat?.ScanMode switch
                {
                    VideoScanMode.TopFieldFirst => VideoScanMode.TopFieldFirst,
                    null or VideoScanMode.Progressive or VideoScanMode.BottomFieldFirst => VideoScanMode.BottomFieldFirst,
                    _ => throw new NotSupportedException("An AVI1 Motion JPEG field pair requires an interleaved output format.")
                };
            }
            VideoFormat format = new(first.Width, first.Height + (second?.Height ?? 0), VideoPixelFormat.Rgba32,
                color with { Matrix = MatrixCoefficients.Rgb, ChromaLocation = ChromaLocation.Unspecified },
                stream.AspectRatioDescription?.Resolve(null), null, scan);
            PlaneLayout[] planes = format.CreateTightLayout();
            using WritableMediaBuffer writable = allocator.AllocateForOverwrite(checked((int)planes[0].EndOffset));
            if (second is null)
            {
                first.WriteRgbaTo(writable.Span, space, token);
            }
            else
            {
                int rowBytes = planes[0].Stride;
                int firstOffset = scan == VideoScanMode.BottomFieldFirst ? rowBytes : 0;
                int secondOffset = rowBytes - firstOffset;
                first.WriteRgbaTo(writable.Span[firstOffset..], space, token, rowBytes * 2);
                second.WriteRgbaTo(writable.Span[secondOffset..], space, token, rowBytes * 2);
            }
            foreach (string warning in first.Warnings) { warningHandler?.Invoke(warning); }
            if (second is not null)
            {
                foreach (string warning in second.Warnings) { warningHandler?.Invoke(warning); }
            }
            using MediaBuffer buffer = writable.Publish();
            return new(format, buffer, planes, packet.PresentationTime, packet.Duration);
        }

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (output is not null)
                {
                    VideoFrame frame = output;
                    output = null;
                    return CodecOutput<VideoFrame>.Available(frame);
                }
                return completed ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void CompleteInput()
        {
            Enter();
            try { EnsureUsable(); completed = true; }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Reset()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                output?.Dispose(); output = null;
                completed = faulted = false;
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Dispose()
        {
            Enter();
            try { disposed = true; output?.Dispose(); output = null; }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The MJPEG decoder requires reset or disposal after a failure."); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            { throw new InvalidOperationException("Concurrent MJPEG codec operations are not supported."); }
        }
    }
}
