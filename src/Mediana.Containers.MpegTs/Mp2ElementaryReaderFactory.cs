// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads raw MPEG Layer II audio with one complete frame per packet.
    /// Known-length random-access sources support indexed positioning.</summary>
    public class Mp2ElementaryReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "mp2.managed";
        public int ProbeLength => Mp2FrameHeader.HeaderBytes;

        public bool CanRead(ReadOnlySpan<byte> prefix) => Mp2FrameHeader.TryRead(prefix, out _);

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            if (source is IRandomAccessByteSource { Length: long length } random)
            {
                return await Mp2IndexedReader.OpenAsync(random, allocator, length, cancellationToken).ConfigureAwait(false);
            }
            byte[] opening = new byte[Mp2FrameHeader.HeaderBytes];
            await source.ReadExactlyAsync(opening, cancellationToken).ConfigureAwait(false);
            return new Mp2ElementaryReader(source, allocator, opening, Mp2FrameHeader.Read(opening));
        }
    }
}
