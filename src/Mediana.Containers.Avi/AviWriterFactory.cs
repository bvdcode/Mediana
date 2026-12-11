// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Containers.Avi
{
    /// <summary>Writes indexed classic RIFF AVI to a seekable destination. Supports one progressive Motion JPEG track.</summary>
    public class AviWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.avi.writer";
        public string FormatId => "avi";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite || !destination.CanSeek)
            {
                throw new ArgumentException("Indexed AVI output requires a seekable writable destination.", nameof(destination));
            }
            if (destination.Position != destination.Length)
            {
                throw new ArgumentException("The destination must be positioned at its end.", nameof(destination));
            }
            if (streams.Count != 1 || streams[0].Kind != MediaKind.Video || streams[0].CodecId != "mjpeg" ||
                streams[0].VideoFormat is not VideoFormat { ScanMode: VideoScanMode.Progressive } format ||
                streams[0].DisplayMatrix != VideoDisplayMatrix.Identity)
            {
                throw new NotSupportedException("Classic AVI writing requires one progressive Motion JPEG track with declared geometry and no display transform.");
            }
            StreamFormats.Mjpeg.Require(streams[0].Format);
            if (format.Width > ushort.MaxValue || format.Height > ushort.MaxValue)
            {
                throw new NotSupportedException("JPEG dimensions cannot exceed 65535 samples per axis.");
            }
            return new AviMjpegWriter(destination, streams[0].StreamIndex, format, allocator);
        }
    }
}
