// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana
{
    /// <summary>Stable random-access identity for an immutable file across borrowed stream lifetimes.</summary>
    internal class MediaStreamBinding : IRandomAccessByteSource
    {
        private readonly bool detachable;
        private RandomAccessStreamByteSource? source;

        internal MediaStreamBinding(Stream stream, bool leaveOpen)
        {
            source = new(stream, leaveOpen);
            Length = source.Length;
            Input = stream;
            detachable = leaveOpen;
        }

        public long? Length { get; }
        internal Stream? Input { get; private set; }

        internal void Attach(Stream stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (source is not null)
            {
                throw new InvalidOperationException("Detach the current input before attaching another stream.");
            }
            if (!stream.CanRead || !stream.CanSeek || stream.Length - stream.Position != Length)
            {
                throw new ArgumentException("The replacement must be a readable, seekable stream over the same file extent.", nameof(stream));
            }
            source = new(stream, leaveOpen: true);
            Input = stream;
        }

        internal ValueTask DetachAsync()
        {
            if (!detachable)
            {
                throw new InvalidOperationException("A sequential input has already been copied to session-owned storage.");
            }
            return ReleaseAsync();
        }

        public ValueTask<int> ReadAtAsync(long offset, Memory<byte> destination, CancellationToken cancellationToken = default) =>
            Current.ReadAtAsync(offset, destination, cancellationToken);

        public ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken = default) =>
            Current.ReadAsync(destination, cancellationToken);

        private RandomAccessStreamByteSource Current => source ?? throw new InvalidOperationException("Attach the input stream before reading.");

        private ValueTask ReleaseAsync()
        {
            RandomAccessStreamByteSource? previous = source;
            source = null;
            Input = null;
            return previous?.DisposeAsync() ?? ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            GC.SuppressFinalize(this);
            return ReleaseAsync();
        }
    }
}
