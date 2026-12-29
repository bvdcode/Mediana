// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana
{
    internal class MediaInput : IAsyncDisposable
    {
        private const int WindowBytes = 64 * 1024;
        private const int WindowCount = 8;
        private const int OperationPoolMaximumArrayLength = 1024 * 1024;
        private const int OperationPoolMaximumArraysPerBucket = 1;
        internal MediaStreamBinding Binding { get; }

        private MediaInput(Stream stream, bool leaveOpen, MediaBufferAllocator allocator)
        {
            Allocator = allocator;
            Binding = new(stream, leaveOpen);
            Source = new ReadAheadByteSource(Binding, Allocator, WindowBytes, WindowCount);
        }

        internal MediaBufferAllocator Allocator { get; }
        internal IRandomAccessByteSource Source { get; }

        internal static void ValidateDestination(Stream? input, Stream destination)
        {
            ArgumentNullException.ThrowIfNull(destination);
            if (!destination.CanWrite || ReferenceEquals(input, destination))
            {
                throw new ArgumentException("Use a writable destination separate from the input.", nameof(destination));
            }
        }

        internal static async ValueTask<MediaInput> OpenAsync(Stream stream, CancellationToken cancellationToken,
            long bufferBudgetBytes = long.MaxValue)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bufferBudgetBytes);
            cancellationToken.ThrowIfCancellationRequested();
            if (!stream.CanRead)
            {
                throw new ArgumentException("A readable input is required.", nameof(stream));
            }
            ArrayPool<byte> pool = ArrayPool<byte>.Create(OperationPoolMaximumArrayLength, OperationPoolMaximumArraysPerBucket);
            MediaBufferAllocator allocator = MediaBufferAllocator.FromArrayPool(bufferBudgetBytes, pool);
            if (stream.CanSeek)
            {
                return new(stream, leaveOpen: true, allocator);
            }

            return await OpenForwardOnlyAsync(stream, allocator, bufferBudgetBytes, cancellationToken).ConfigureAwait(false);
        }

        private static async ValueTask<MediaInput> OpenForwardOnlyAsync(Stream stream, MediaBufferAllocator allocator,
            long bufferBudgetBytes, CancellationToken cancellationToken)
        {
            const int cacheBytes = WindowBytes * WindowCount;
            if (bufferBudgetBytes < cacheBytes)
            {
                throw new MediaMemoryLimitException(cacheBytes, bufferBudgetBytes);
            }
            FileStream temporary = CreateTemporaryFile();
            MediaInput? result = null;
            try
            {
                await using StreamByteSource source = new(stream, leaveOpen: true);
                using (WritableMediaBuffer window = allocator.Allocate(WindowBytes))
                {
                    int read;
                    while ((read = await source.ReadAsync(window.Memory, cancellationToken).ConfigureAwait(false)) != 0)
                    {
                        await temporary.WriteAsync(window.Memory[..read], cancellationToken).ConfigureAwait(false);
                    }
                }
                await temporary.FlushAsync(cancellationToken).ConfigureAwait(false);
                temporary.Position = 0;
                result = new(temporary, leaveOpen: false, allocator);
                return result;
            }
            finally
            {
                if (result is null)
                {
                    await temporary.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        internal static FileStream CreateTemporaryFile()
        {
            FileStreamOptions options = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            return new(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                await Source.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                await Binding.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
