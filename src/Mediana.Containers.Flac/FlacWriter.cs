// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Flac
{
    internal class FlacWriter : IContainerWriter
    {
        private const int StreamInfoOffset = 8;

        private readonly Stream destination;
        private readonly byte[] header;
        private readonly FlacPacketSequence sequence;
        private readonly bool seekable;
        private long start;
        private int minimumFrameBytes = FlacConfiguration.MaximumFrameSizeField;
        private int maximumFrameBytes;
        private bool completed;
        private bool faulted;
        private bool disposed;
        private int busy;

        internal FlacWriter(Stream destination, EncodedStreamInfo stream, FlacConfiguration configuration)
        {
            this.destination = destination;
            seekable = destination.CanSeek;
            sequence = new(stream.StreamIndex, configuration);
            header = CreateHeader(stream.Configuration.Span, configuration.DefaultChannelMask);
        }

        public async ValueTask WritePacketAsync(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                ArgumentNullException.ThrowIfNull(packet);
                cancellationToken.ThrowIfCancellationRequested();
                FlacFrameHeader frame = sequence.Validate(packet, out long end);
                int length = packet.Data.Length;
                if (end > FlacConfiguration.MaximumSampleCount || length > FlacConfiguration.MaximumFrameSizeField)
                {
                    throw new InvalidDataException("The FLAC frame length or sample count exceeds the STREAMINFO field.");
                }
                bool written = false;
                try
                {
                    if (sequence.Samples == 0)
                    {
                        if (seekable) { start = destination.Position; }
                        await destination.WriteAsync(header, cancellationToken).ConfigureAwait(false);
                    }
                    await destination.WriteAsync(packet.Data, cancellationToken).ConfigureAwait(false);
                    sequence.Advance(packet.PresentationTime, frame, end);
                    minimumFrameBytes = Math.Min(minimumFrameBytes, length);
                    maximumFrameBytes = Math.Max(maximumFrameBytes, length);
                    written = true;
                }
                finally
                {
                    faulted = !written;
                }
            }
            finally { Exit(); }
        }

        public async ValueTask CompleteAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                EnsureOpen();
                cancellationToken.ThrowIfCancellationRequested();
                sequence.ValidateComplete();
                if (seekable)
                {
                    bool written = false;
                    try
                    {
                        long end = destination.Position;
                        Memory<byte> streamInfo = header.AsMemory(StreamInfoOffset, FlacConfiguration.StreamInfoBytes);
                        FlacConfiguration.WriteStreamTotals(streamInfo.Span, minimumFrameBytes, maximumFrameBytes, sequence.Samples);
                        destination.Position = checked(start + StreamInfoOffset);
                        await destination.WriteAsync(streamInfo, cancellationToken).ConfigureAwait(false);
                        destination.Position = end;
                        written = true;
                    }
                    finally
                    {
                        faulted = !written;
                    }
                }
                completed = true;
            }
            finally { Exit(); }
        }

        public ValueTask DisposeAsync()
        {
            Enter();
            try
            {
                disposed = true;
                return ValueTask.CompletedTask;
            }
            finally { Exit(); }
        }

        private static byte[] CreateHeader(ReadOnlySpan<byte> streamInfo, uint channelMask)
        {
            const int metadataHeaderBytes = 4;
            const byte lastVorbisComment = 0x84;
            byte[] comment = VorbisComments.WriteSingle("Mediana"u8,
                FormattableString.Invariant($"{FlacConfiguration.ChannelMaskCommentName}=0x{channelMask:X}"));
            int commentStart = StreamInfoOffset + FlacConfiguration.StreamInfoBytes;
            byte[] data = new byte[commentStart + metadataHeaderBytes + comment.Length];
            "fLaC"u8.CopyTo(data);
            data[7] = FlacConfiguration.StreamInfoBytes;
            streamInfo.CopyTo(data.AsSpan(StreamInfoOffset));
            BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(commentStart), ((uint)lastVorbisComment << 24) | (uint)comment.Length);
            comment.CopyTo(data.AsSpan(commentStart + metadataHeaderBytes));
            return data;
        }

        private void EnsureOpen()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (completed || faulted) { throw new InvalidOperationException("The native FLAC writer is finished or failed."); }
        }

        private void Enter()
        {
            if (Interlocked.Exchange(ref busy, 1) != 0)
            {
                throw new InvalidOperationException("Concurrent native FLAC writer operations are not supported.");
            }
        }

        private void Exit() => Volatile.Write(ref busy, 0);
    }
}
