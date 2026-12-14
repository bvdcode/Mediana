// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads ISO/IEC 11172-1 and 13818-1 MPEG program streams.
    /// Complete mode indexes MPEG-1/2 video pictures and MPEG Layer II audio frames.</summary>
    public class MpegPsReaderFactory : IContainerReaderFactory
    {
        private readonly MpegSystemsReadMode mode;

        public MpegPsReaderFactory() : this(MpegSystemsReadMode.Complete) { }

        public MpegPsReaderFactory(MpegSystemsReadMode mode)
        {
            if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
            this.mode = mode;
        }

        public string ImplementationId => "mpegps.managed";
        public int ProbeLength => 5;
        public bool CanRead(ReadOnlySpan<byte> prefix) =>
            prefix.Length >= ProbeLength && prefix[..4].SequenceEqual(new byte[] { 0, 0, 1, 0xba }) &&
            ((prefix[4] & 0xc0) == 0x40 || (prefix[4] & 0xf0) == 0x20);

        public ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default) =>
            MpegPsDemultiplexer.OpenAsync(MpegSystemsReader.RequireRandomAccess(source), allocator, mode, null, cancellationToken);

        public ValueTask<IContainerReader> OpenSelectedAsync(IByteSource source, MediaBufferAllocator allocator,
            ContainerStreamSelection selection, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(selection);
            return MpegPsDemultiplexer.OpenAsync(MpegSystemsReader.RequireRandomAccess(source), allocator, mode, selection, cancellationToken);
        }
    }
}
