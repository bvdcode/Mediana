// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Containers;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    public class AviReaderFactory : IContainerCueIndexFactory
    {
        private readonly AviReadOptions options;

        public AviReaderFactory() : this(new())
        {
        }

        public AviReaderFactory(AviReadOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            _ = options.ValidationMode.AllowsRecovery();
            this.options = options;
        }

        public string ImplementationId => "avi.managed";
        public int ProbeLength => 12;
        public bool CanRead(ReadOnlySpan<byte> prefix) => prefix.Length >= ProbeLength
            && prefix[..4].SequenceEqual("RIFF"u8) && prefix.Slice(8, 4).SequenceEqual("AVI "u8);

        public ValueTask<IContainerCueIndex> OpenCueIndexAsync(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            int? videoStreamIndex = null, CancellationToken cancellationToken = default) =>
            AviReader.OpenCueIndexAsync(source, allocator, options, videoStreamIndex, cancellationToken);

        public ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) => OpenCoreAsync(source, allocator, null, cancellationToken);

        public ValueTask<IContainerReader> OpenSelectedAsync(IByteSource source, MediaBufferAllocator allocator,
            ContainerStreamSelection selection, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(selection);
            return OpenCoreAsync(source, allocator, selection, cancellationToken);
        }

        private async ValueTask<IContainerReader> OpenCoreAsync(IByteSource source, MediaBufferAllocator allocator,
            ContainerStreamSelection? selection, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            if (source is not IRandomAccessByteSource random)
            {
                throw new NotSupportedException("AVI indexing requires a known-length random access source.");
            }
            return await AviReader.OpenAsync(random, allocator, options, selection, cancellationToken).ConfigureAwait(false);
        }
    }
}
