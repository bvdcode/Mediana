// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Streaming.Hls;

namespace Mediana
{
    internal class MeasuredHlsSegment(MediaBufferAllocator allocator) : Stream
    {
        private const int BlockSize = 64 * 1024;
        private readonly List<WritableMediaBuffer> blocks = [];
        private long length;
        private bool disposed;

        internal HlsMediaSegment Segment { get; private set; }

        internal static async ValueTask<MeasuredHlsSegment> CaptureAsync(HlsVodSchedule plan, MediaBufferAllocator allocator,
            CancellationToken token)
        {
            MeasuredHlsSegment output = new(allocator);
            bool complete = false;
            try
            {
                output.Segment = await plan.WriteSegmentAsync(0, output, token).ConfigureAwait(false);
                complete = true;
                return output;
            }
            finally
            {
                if (!complete) { await output.DisposeAsync().ConfigureAwait(false); }
            }
        }

        internal async ValueTask<HlsMediaSegment> ReplayAsync(Stream destination, CancellationToken token)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            long remaining = length;
            foreach (WritableMediaBuffer block in blocks)
            {
                token.ThrowIfCancellationRequested();
                int count = (int)Math.Min(remaining, BlockSize);
                await destination.WriteAsync(block.Memory[..count], token).ConfigureAwait(false);
                remaining -= count;
            }
            await destination.FlushAsync(token).ConfigureAwait(false);
            return Segment;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            while (!buffer.IsEmpty)
            {
                int offset = (int)(length % BlockSize);
                if (offset == 0)
                {
                    blocks.EnsureCapacity(checked(blocks.Count + 1));
                    blocks.Add(allocator.Allocate(BlockSize));
                }
                int count = Math.Min(BlockSize - offset, buffer.Length);
                buffer[..count].CopyTo(blocks[^1].Span[offset..]);
                buffer = buffer[count..];
                length += count;
            }
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Write(buffer.Span);
            return ValueTask.CompletedTask;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !disposed;
        public override long Length => length;
        public override long Position { get => length; set => throw new NotSupportedException(); }
        public override void Flush() => ObjectDisposedException.ThrowIf(disposed, this);
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed)
            {
                disposed = true;
                MediaResourceCleanup.DisposeAll(blocks);
                blocks.Clear();
            }
            base.Dispose(disposing);
        }
    }
}
