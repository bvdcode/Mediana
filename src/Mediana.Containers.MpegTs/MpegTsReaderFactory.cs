// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads ISO/IEC 13818-1 transport streams, including fixed 192- and 204-byte packet envelopes.</summary>
    public class MpegTsReaderFactory : IContainerReaderFactory
    {
        private readonly MpegSystemsReadMode mode;

        public MpegTsReaderFactory() : this(MpegSystemsReadMode.Complete) { }

        public MpegTsReaderFactory(MpegSystemsReadMode mode)
        {
            if (!Enum.IsDefined(mode)) { throw new ArgumentOutOfRangeException(nameof(mode)); }
            this.mode = mode;
        }

        /// <summary>In progressive mode, the opening scan can wait this many input bytes for a first
        /// PES from each announced track. A selected preview only waits for its requested stream.</summary>
        public int StreamDiscoveryBytes { get; init; } = 512 * 1024;

        public string ImplementationId => "mpegts.managed";
        public int ProbeLength => 409;

        public bool CanRead(ReadOnlySpan<byte> prefix) => Detect(prefix) != 0;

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
            ArgumentOutOfRangeException.ThrowIfNegative(StreamDiscoveryBytes);
            IRandomAccessByteSource random = MpegSystemsReader.RequireRandomAccess(source);
            byte[] prefix = new byte[(int)Math.Min(ProbeLength, random.Length!.Value)];
            await random.ReadExactlyAtAsync(0, prefix, cancellationToken).ConfigureAwait(false);
            int stride = Detect(prefix);
            if (stride == 0) { throw new InvalidDataException("MPEG-TS packet spacing could not be recognized."); }
            int syncOffset = stride == 192 ? 4 : 0;
            if (random.Length.Value % stride != 0)
            {
                throw new InvalidDataException("MPEG-TS ends with a partial transport packet.");
            }
            return mode switch
            {
                MpegSystemsReadMode.Complete => await MpegTsDemultiplexer.OpenAsync(random, allocator, stride, syncOffset, cancellationToken).ConfigureAwait(false),
                MpegSystemsReadMode.Progressive => await MpegSystemsReader.OpenProgressiveAsync(random, allocator, "mpegts",
                    window => new MpegTsDemultiplexer(window, stride, syncOffset), selection, cancellationToken, StreamDiscoveryBytes).ConfigureAwait(false),
                _ => throw new InvalidOperationException("Invalid MPEG systems read mode.")
            };
        }

        private static int Detect(ReadOnlySpan<byte> data)
        {
            if (HasSync(data, 0, 188)) { return 188; }
            if (HasSync(data, 4, 192)) { return 192; }
            return HasSync(data, 0, 204) ? 204 : 0;
        }

        private static bool HasSync(ReadOnlySpan<byte> data, int start, int stride) =>
            data.Length > start + 2 * stride && data[start] == 0x47 &&
            data[start + stride] == 0x47 && data[start + 2 * stride] == 0x47;
    }
}
