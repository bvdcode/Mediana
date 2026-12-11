// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vp8
{
    internal class Vp8Decoder(EncodedStreamInfo stream, MediaBufferAllocator allocator) : IMediaCodec<MediaPacket, VideoFrame>
    {
        private readonly Vp8PictureDecoder colorPictures = new(allocator);
        private readonly Vp8PictureDecoder? alphaPictures = stream.Format == StreamFormats.Vp8WithAlpha
            ? new(allocator, reconstructChroma: false) : null;
        private Vp8PictureLayout layout;
        private PlaneLayout[]? planes;
        private VideoFormat? format;
        private VideoFrame? output;
        private bool completed, disposed, faulted;
        private int busy;

        public CodecInputStatus TrySend(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter(); bool success = false;
            try
            {
                EnsureUsable(); ArgumentNullException.ThrowIfNull(packet); cancellationToken.ThrowIfCancellationRequested();
                if (completed) { throw new InvalidOperationException("VP8 input is complete."); }
                if (output is not null) { success = true; return CodecInputStatus.OutputRequired; }
                if (packet.StreamIndex != stream.StreamIndex) { throw new ArgumentException("The packet belongs to a different VP8 stream.", nameof(packet)); }
                Vp8UncompressedHeader tag = Vp8UncompressedHeader.Parse(packet.Data.Span);
                if (tag.KeyFrame) { OpenPicture(tag); }
                if (format is null || planes is null) { throw new InvalidDataException("VP8 decoding requires an opening keyframe."); }
                using MediaBuffer? alpha = alphaPictures is null ? null : DecodeAlpha(packet, tag.ShowFrame, cancellationToken);
                ReadOnlySpan<byte> alphaPlane = tag.ShowFrame && alpha is not null ? alpha.Memory.Span[..layout.LumaBytes] : [];
                using MediaBuffer picture = colorPictures.Decode(packet.Data, tag, layout, cancellationToken, alphaPlane);
                if (tag.ShowFrame)
                {
                    output = new(format, picture, planes, packet.PresentationTime, packet.Duration);
                }
                success = true; return CodecInputStatus.Accepted;
            }
            finally
            {
                if (!success) { faulted = true; ReleasePictures(); }
                Volatile.Write(ref busy, 0);
            }
        }

        private void OpenPicture(Vp8UncompressedHeader tag)
        {
            bool hasAlpha = alphaPictures is not null;
            layout = new(tag.Width, tag.Height);
            planes = layout.CreatePlanes(hasAlpha);
            SampleAspectRatio horizontal = Scale(tag.HorizontalScale), vertical = Scale(tag.VerticalScale);
            SampleAspectRatio aspect = new(horizontal.Numerator * vertical.Denominator, horizontal.Denominator * vertical.Numerator);
            VideoColorInfo color = new(Matrix: MatrixCoefficients.Bt601, Range: ColorRange.Limited, ChromaLocation: ChromaLocation.Center);
            format = new(tag.Width, tag.Height, hasAlpha ? VideoPixelFormat.Yuva420P8 : VideoPixelFormat.Yuv420P8, color,
                stream.AspectRatioDescription?.Resolve(aspect) ?? aspect, stream.ColorDescription);
        }

        private MediaBuffer? DecodeAlpha(MediaPacket packet, bool visible, CancellationToken token)
        {
            if (!packet.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView data))
            {
                if (visible)
                {
                    throw new InvalidDataException("A visible VP8 picture in the alpha representation requires a coded alpha frame.");
                }
                return null;
            }
            Vp8UncompressedHeader tag = Vp8UncompressedHeader.Parse(data.Data.Span);
            if (visible && !tag.ShowFrame)
            {
                throw new InvalidDataException("A visible VP8 picture requires a visible alpha frame.");
            }
            return alphaPictures!.Decode(data.Data, tag, layout, token);
        }

        private static SampleAspectRatio Scale(int code) => code switch
        {
            0 => new(1, 1),
            1 => new(5, 4),
            2 => new(5, 3),
            3 => new(2, 1),
            _ => throw new InvalidDataException("Invalid VP8 display scale.")
        };

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable(); cancellationToken.ThrowIfCancellationRequested();
                if (output is not null) { VideoFrame frame = output; output = null; return CodecOutput<VideoFrame>.Available(frame); }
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
            try { ObjectDisposedException.ThrowIf(disposed, this); ReleasePictures(); completed = faulted = false; }
            finally { Volatile.Write(ref busy, 0); }
        }

        public void Dispose()
        {
            Enter();
            try { disposed = true; ReleasePictures(); }
            finally { Volatile.Write(ref busy, 0); }
        }

        private void ReleasePictures()
        {
            output?.Dispose();
            output = null;
            colorPictures.Reset();
            alphaPictures?.Reset();
            format = null;
            planes = null;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The VP8 decoder requires reset or disposal after a failure."); }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { throw new InvalidOperationException("Concurrent VP8 codec operations are not supported."); }
        }
    }
}
