// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.Av1
{
    internal class Av1Decoder(EncodedStreamInfo stream, MediaBufferAllocator allocator, Av1Configuration configuration,
        bool outputAllSpatialLayers, int? maximumPicturePixels = null) : IMediaCodec<MediaPacket, VideoFrame>
    {
        private const int SpatialLayerCount = 4;
        private Av1PictureDecoder? pictures;
        private Av1FrameHeader? layoutHeader;
        private VideoFormat? format;
        private PlaneLayout[]? planes;
        private PlaneLayout[]? displayPlanes;
        private int displayLength;
        private VideoFrame? output;
        private Queue<VideoFrame>? additionalOutput;
        private bool completed;
        private bool disposed;
        private bool faulted;
        private int busy;

        public CodecInputStatus TrySend(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            return Send(packet, default, cancellationToken);
        }

        internal CodecInputStatus TrySend(ReadOnlySpan<byte> data, CancellationToken cancellationToken) =>
            Send(null, data, cancellationToken);

        private CodecInputStatus Send(MediaPacket? packet, ReadOnlySpan<byte> data, CancellationToken cancellationToken)
        {
            Enter();
            bool success = false;
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (completed)
                {
                    throw new InvalidOperationException("AV1 input is complete.");
                }
                if (output is not null)
                {
                    success = true;
                    return CodecInputStatus.OutputRequired;
                }
                if (packet is not null && packet.StreamIndex != stream.StreamIndex)
                {
                    throw new ArgumentException("The packet belongs to a different AV1 stream.", nameof(packet));
                }
                pictures ??= new(allocator, configuration, maximumPicturePixels);
                Av1FrameUnitReader units = new(packet is null ? data : packet.Data.Span);
                bool hasFrame = false;
                int visibleLayer = -1;
                while (units.TryRead(out ReadOnlySpan<byte> unit, cancellationToken))
                {
                    hasFrame = true;
                    using Av1Picture? picture = pictures.DecodeSelected(unit, out Av1ObuLayer layer, cancellationToken);
                    if (picture is null || !picture.Header.ShowFrame) { continue; }
                    if (layer.SpatialId <= visibleLayer)
                    {
                        throw new InvalidDataException("AV1 shown spatial layers must occur once and in ascending order in a temporal unit.");
                    }
                    visibleLayer = layer.SpatialId;
                    Publish(picture, packet?.PresentationTime, packet?.Duration, cancellationToken);
                }
                if (!hasFrame) { throw new InvalidDataException("The AV1 access unit is empty."); }
                success = true;
                return CodecInputStatus.Accepted;
            }
            finally
            {
                if (!success)
                {
                    faulted = true;
                    ReleasePictures();
                }
                Volatile.Write(ref busy, 0);
            }
        }

        private void Publish(Av1Picture picture, MediaTimestamp? timestamp, MediaDuration? duration, CancellationToken cancellationToken)
        {
            if (output is not null && outputAllSpatialLayers)
            {
                additionalOutput ??= new(SpatialLayerCount - 1);
                additionalOutput.Enqueue(CreateFrame(picture, timestamp, duration, cancellationToken));
                return;
            }
            output?.Dispose();
            output = null;
            output = CreateFrame(picture, timestamp, duration, cancellationToken);
        }

        private VideoFrame CreateFrame(Av1Picture picture, MediaTimestamp? timestamp, MediaDuration? duration, CancellationToken cancellationToken)
        {
            Av1FrameHeader header = picture.Header;
            if (layoutHeader is not Av1FrameHeader previous || previous.Geometry != header.Geometry || previous.SuperResolution != header.SuperResolution || previous.RenderWidth != header.RenderWidth || previous.RenderHeight != header.RenderHeight)
            {
                format = Av1VideoFormat.Create(header, stream);
                planes = Av1VideoFormat.Layout(header.PixelGeometry);
                displayPlanes = format.CreateTightLayout();
                PlaneLayout last = displayPlanes[^1];
                displayLength = checked(last.Offset + last.Stride * last.Height);
                layoutHeader = header;
            }
            if (header.Grain is not Av1GrainParameters grain)
            {
                return new(format!, picture.Pixels, planes!, timestamp, duration);
            }
            using WritableMediaBuffer display = allocator.Allocate(displayLength);
            switch (header.PixelGeometry.BitDepth)
            {
                case 8:
                    Av1GrainSynthesis.Apply(grain, header.PixelGeometry.Width, header.PixelGeometry.Height, header.PixelGeometry.Monochrome,
                        header.Geometry.MatrixCoefficients == 0, picture.Pixels.Memory.Span, planes!, display.Span, displayPlanes!, allocator, cancellationToken,
                        header.PixelGeometry.ChromaShiftX, header.PixelGeometry.ChromaShiftY);
                    break;
                case 10:
                case 12:
                    Av1GrainSynthesis.Apply(grain, header.PixelGeometry.Width, header.PixelGeometry.Height, header.PixelGeometry.BitDepth, header.PixelGeometry.Monochrome,
                        header.Geometry.MatrixCoefficients == 0, MemoryMarshal.Cast<byte, ushort>(picture.Pixels.Memory.Span), planes!,
                        MemoryMarshal.Cast<byte, ushort>(display.Span), displayPlanes!, allocator, cancellationToken,
                        header.PixelGeometry.ChromaShiftX, header.PixelGeometry.ChromaShiftY);
                    break;
                default:
                    throw new InvalidDataException("The AV1 grain sample depth is invalid.");
            }
            using MediaBuffer pixels = display.Publish();
            return new(format!, pixels, displayPlanes!, timestamp, duration);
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
                    additionalOutput?.TryDequeue(out output);
                    return CodecOutput<VideoFrame>.Available(frame);
                }
                return completed ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
            }
            finally
            {
                Volatile.Write(ref busy, 0);
            }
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
                ReleasePictures();
                completed = false;
                faulted = false;
            }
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
            if (additionalOutput is not null)
            {
                while (additionalOutput.TryDequeue(out VideoFrame? frame)) { frame.Dispose(); }
            }
            pictures?.Dispose();
            pictures = null;
            layoutHeader = null;
            format = null;
            planes = null;
            displayPlanes = null;
            displayLength = 0;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted)
            {
                throw new InvalidOperationException("The AV1 decoder requires reset or disposal after a failure.");
            }
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent AV1 codec operations are not supported.");
            }
        }
    }
}
