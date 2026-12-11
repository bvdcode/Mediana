// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Containers.Id3;
using Mediana.Core.Memory;
using Mediana.IO;

using Mediana.Formats.Audio;

namespace Mediana.Containers.Mp3
{
    public class Mp3ReaderFactory : IContainerReaderFactory
    {
        private readonly Mp3ReadOptions options;

        public Mp3ReaderFactory(Mp3ReadOptions? options = null)
        {
            this.options = options ?? new Mp3ReadOptions();
            this.options.Validate();
        }

        public string ImplementationId => "mp3.managed";
        public bool SupportsLeadingId3v2 => true;
        public int ProbeLength => 4;
        public bool CanRead(ReadOnlySpan<byte> prefix) => prefix.Length >= ProbeLength
            && (Id3TagHeader.HasSignature(prefix) || Mp3FrameHeader.HasLayer3Sync(prefix));

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) =>
            await Mp3Reader.OpenAsync(source, allocator, options, cancellationToken).ConfigureAwait(false);
    }
}
