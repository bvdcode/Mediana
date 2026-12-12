// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.HuffYuv
{
    internal class HuffYuvDecoder : IMediaCodec<MediaPacket, VideoFrame>
    {
        private readonly int streamIndex;
        private readonly HuffYuvConfiguration configuration;
        private readonly MediaBufferAllocator allocator;
        private readonly HuffYuvTables tables;
        private readonly VideoFormat format;
        private readonly PlaneLayout[] layout;
        private readonly int bufferBytes;
        private VideoFrame? output;
        private bool completed;
        private bool faulted;
        private bool disposed;
        private int busy;

        internal HuffYuvDecoder(EncodedStreamInfo stream, HuffYuvConfiguration configuration, MediaBufferAllocator allocator)
        {
            streamIndex = stream.StreamIndex;
            this.configuration = configuration;
            this.allocator = allocator;
            tables = HuffYuvTables.Read(configuration);
            VideoColorInfo? color = configuration.PixelFormat == VideoPixelFormat.Rgba32
                ? new(ColorPrimaries.Unspecified, TransferFunction.Unspecified, MatrixCoefficients.Rgb, ColorRange.Full,
                    ChromaLocation.Unspecified) : null;
            format = new(configuration.Width, configuration.Height, configuration.PixelFormat, color,
                stream.AspectRatioDescription?.Value, stream.ColorDescription);
            layout = format.CreateTightLayout();
            bufferBytes = checked(layout[^1].Offset + layout[^1].Stride * layout[^1].Height);
        }

        public CodecInputStatus TrySend(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different HuffYUV stream.", nameof(packet));
            }
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (completed) { throw new InvalidOperationException("HuffYUV input is complete."); }
                if (output is not null) { return CodecInputStatus.OutputRequired; }

                bool decoded = false;
                try
                {
                    output = Decode(packet, cancellationToken);
                    decoded = true;
                    return CodecInputStatus.Accepted;
                }
                finally { faulted = !decoded; }
            }
            finally { Exit(); }
        }

        private VideoFrame Decode(MediaPacket packet, CancellationToken token)
        {
            ReadOnlySpan<byte> bytes = packet.Data.Span;
            if (!HuffYuvRandomAccessInspector.IsCompleteWordPacket(bytes.Length))
            {
                throw new InvalidDataException("A HuffYUV packet requires full 32-bit words.");
            }
            long minimumCodes = (long)configuration.Width * configuration.Height * configuration.CodedBits / 8;
            if (minimumCodes - 4 > (long)(bytes.Length - 4) * 8)
            {
                throw new InvalidDataException("The HuffYUV packet has too few bits for the coded picture.");
            }
            uint seed = BinaryPrimitives.ReadUInt32LittleEndian(bytes);
            HuffYuvBitReader reader = new(bytes[sizeof(uint)..]);
            using WritableMediaBuffer pixels = allocator.Allocate(bufferBytes);
            if (configuration.CodedBits == 16)
            {
                HuffYuvYuv422Picture.Decode(ref reader, seed, configuration, tables, pixels.Span, layout, token);
            }
            else
            {
                HuffYuvRgbPicture.Decode(ref reader, seed, configuration, tables, pixels.Span, layout[0].Stride, token);
            }
            using MediaBuffer buffer = pixels.Publish();
            return new(format, buffer, layout, packet.PresentationTime ?? packet.DecodeTime, packet.Duration);
        }

        public CodecOutput<VideoFrame> Receive(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureUsable();
                cancellationToken.ThrowIfCancellationRequested();
                if (output is not VideoFrame frame)
                {
                    return completed ? CodecOutput<VideoFrame>.EndOfStream : CodecOutput<VideoFrame>.InputRequired;
                }
                output = null;
                return CodecOutput<VideoFrame>.Available(frame);
            }
            finally { Exit(); }
        }

        public void CompleteInput()
        {
            Enter();
            try { EnsureUsable(); completed = true; }
            finally { Exit(); }
        }

        public void Reset()
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                Release();
                completed = faulted = false;
            }
            finally { Exit(); }
        }

        public void Dispose()
        {
            Enter();
            try { disposed = true; Release(); }
            finally { Exit(); }
        }

        private void Release()
        {
            output?.Dispose();
            output = null;
        }

        private void EnsureUsable()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (faulted) { throw new InvalidOperationException("The HuffYUV decoder requires a reset after failure."); }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent HuffYUV decoder operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}
