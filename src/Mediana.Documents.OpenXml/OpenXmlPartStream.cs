// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.OpenXml
{
    internal class OpenXmlPartStream(Stream source, long length, CancellationToken token) : Stream
    {
        private long _position;
        public override bool CanRead => source.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            token.ThrowIfCancellationRequested();
            if (buffer.IsEmpty) { return 0; }
            if (_position == length)
            {
                if (source.ReadByte() != -1) { throw new InvalidDataException("OPC part exceeds its declared length."); }
                return 0;
            }
            int count = source.Read(buffer[..(int)Math.Min(buffer.Length, length - _position)]);
            if (count == 0) { throw new InvalidDataException("Truncated OPC part."); }
            _position += count;
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            token.ThrowIfCancellationRequested();
            cancellationToken.ThrowIfCancellationRequested();
            if (buffer.IsEmpty) { return 0; }
            using CancellationTokenSource? combined = token.CanBeCanceled && cancellationToken.CanBeCanceled && token != cancellationToken
                ? CancellationTokenSource.CreateLinkedTokenSource(token, cancellationToken) : null;
            CancellationToken readToken = combined?.Token ?? (token.CanBeCanceled ? token : cancellationToken);
            if (_position == length)
            {
                int extra = await source.ReadAsync(buffer[..1], readToken).ConfigureAwait(false);
                if (extra != 0) { throw new InvalidDataException("OPC part exceeds its declared length."); }
                return 0;
            }
            int count = await source.ReadAsync(buffer[..(int)Math.Min(buffer.Length, length - _position)], readToken).ConfigureAwait(false);
            if (count == 0) { throw new InvalidDataException("Truncated OPC part."); }
            _position += count;
            return count;
        }

        internal async ValueTask VerifyEndAsync(CancellationToken cancellationToken)
        {
            _ = await ReadAsync(new byte[1], cancellationToken).ConfigureAwait(false);
        }

        public override ValueTask DisposeAsync() => source.DisposeAsync();
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) { source.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
