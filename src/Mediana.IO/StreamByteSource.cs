// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.IO
{
    public class StreamByteSource : IByteSource
    {
        private readonly Stream stream;
        private readonly bool leaveOpen;
        private bool disposed;

        public StreamByteSource(Stream stream, bool leaveOpen = false)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (!stream.CanRead)
            {
                throw new ArgumentException("The stream must be readable.", nameof(stream));
            }
            this.stream = stream;
            this.leaveOpen = leaveOpen;
            if (stream.CanSeek)
            {
                try
                {
                    Origin = stream.Position;
                    Length = stream.Length - Origin;
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    MediaReadErrors.RecordSourceFailure(error);
                    throw;
                }
            }
        }

        private protected long Origin { get; }
        public long? Length { get; }

        public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await stream.ReadAsync(destination, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                MediaReadErrors.RecordSourceFailure(error);
                throw;
            }
        }

        protected void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

        public async ValueTask DisposeAsync()
        {
            if (!disposed)
            {
                disposed = true;
                if (!leaveOpen)
                {
                    await stream.DisposeAsync().ConfigureAwait(false);
                }
            }
            GC.SuppressFinalize(this);
        }
    }
}
