// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1
{
    internal class Av1IntraEncoder : IMediaEncoder<VideoFrame>
    {
        private readonly VideoFormat format;
        private readonly MediaBufferAllocator allocator;
        private readonly Av1EncodingHeaders headers;
        private readonly int quantizerIndex;
        private readonly bool temporalDelimiter;
        private MediaPacket? pending;
        private bool complete;
        private bool disposed;

        internal Av1IntraEncoder(VideoFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int quantizerIndex, int streamIndex,
            bool temporalDelimiter)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            timeBase.Validate();
            ArgumentOutOfRangeException.ThrowIfNegative(quantizerIndex);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(quantizerIndex, byte.MaxValue);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            bool monochrome = format.PixelFormat == VideoPixelFormat.Gray8;
            if (format.ScanMode != VideoScanMode.Progressive || (!monochrome && format.PixelFormat != VideoPixelFormat.Yuv420P8))
            {
                throw new NotSupportedException("AV1 encoding requires progressive gray8 or yuv420p8 input.");
            }
            if (!Av1TileInfo.SupportsSingle64Tile(format.Width, format.Height))
            {
                throw new NotSupportedException("The picture cannot fit inside one AV1 tile with 64-sample superblocks.");
            }
            this.format = format;
            this.allocator = allocator;
            this.quantizerIndex = quantizerIndex;
            this.temporalDelimiter = temporalDelimiter;
            headers = new(format, monochrome, quantizerIndex);
            Stream = new(streamIndex, MediaKind.Video, Av1CodecConfigurationRecord.CodecId, StreamFormats.Av1, timeBase, headers.Configuration,
                displayMatrix: VideoDisplayMatrix.Identity)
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
            if (complete) { throw new InvalidOperationException("AV1 input has already ended."); }
            if (pending is not null) { return CodecInputStatus.OutputRequired; }
            if (input.Format.Width != format.Width || input.Format.Height != format.Height ||
                input.Format.PixelFormat != format.PixelFormat || input.Format.ScanMode != format.ScanMode ||
                input.Format.SampleAspectRatio != format.SampleAspectRatio ||
                input.Format.GetColorInterpretation() != format.GetColorInterpretation())
            {
                throw new ArgumentException("The picture format differs from the AV1 stream declaration.", nameof(input));
            }

            using Av1EncodedBuffer output = new(allocator, Math.Min(4096, 64 + format.Width * format.Height));
            int frameSizeOffset = headers.StartPacket(output, temporalDelimiter);
            Av1SequenceHeader sequence = headers.Sequence;
            Span<ushort> probabilities = stackalloc ushort[Av1DefaultCdfs.Count];
            Span<byte> contexts = stackalloc byte[Av1IntraTileEncoder.ContextSize(sequence, quantizerIndex)];
            using WritableMediaBuffer? edges = quantizerIndex == 0 ? null : allocator.Allocate(Av1ReconstructionEdges.Size(sequence));
            Span<byte> reconstructedEdges = edges is not null ? edges.Span : default;
            Av1IntraTileEncoder tile = new(output, input, sequence, quantizerIndex, probabilities, contexts, reconstructedEdges);
            tile.Encode(cancellationToken);
            Av1EncodingHeaders.FinishPacket(output, frameSizeOffset);
            using MediaBuffer encoded = output.Publish();
            pending = new(Stream.StreamIndex, encoded, input.Timestamp, input.Timestamp, input.Duration, isKeyFrame: true);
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
