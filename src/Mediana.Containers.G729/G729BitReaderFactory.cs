// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.G729
{
    /// <summary>Opens an 8 kbps G.729 G.192 word-serial BIT stream.</summary>
    public class G729BitReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "g729-bit.managed";
        public int ProbeLength => G729Serial.BytesPerFrame;

        public bool CanRead(ReadOnlySpan<byte> prefix) => G729Serial.IsFrame(prefix);

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) =>
            await G729BitReader.OpenAsync(source, allocator, cancellationToken).ConfigureAwait(false);
    }
}
