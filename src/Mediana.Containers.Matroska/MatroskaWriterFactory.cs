// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Containers.Matroska
{
    /// <summary>Writes indexed Matroska with one progressive, intra-only FFV1 v3 video track to a seekable stream.</summary>
    public class MatroskaWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.matroska.writer";
        public string FormatId => "matroska";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite || !destination.CanSeek || destination.Position != destination.Length)
            {
                throw new ArgumentException("Indexed Matroska requires a writable, seekable destination positioned at its end.", nameof(destination));
            }
            if (streams.Count != 1 || streams[0].Kind != MediaKind.Video || streams[0].CodecId != Ffv1StreamConfiguration.CodecId ||
                streams[0].VideoFormat is not VideoFormat { ScanMode: VideoScanMode.Progressive } format ||
                streams[0].DisplayMatrix != VideoDisplayMatrix.Identity)
            {
                throw new NotSupportedException("Matroska writing requires one progressive FFV1 video track with no display transform.");
            }
            EncodedStreamInfo track = streams[0];
            StreamFormats.Ffv1.Require(track.Format);
            Ffv1StreamConfiguration configuration = Ffv1StreamConfiguration.Read(track.Configuration);
            if (configuration.ExtraData.IsEmpty || configuration.Width != format.Width || configuration.Height != format.Height)
            {
                throw new InvalidDataException("The FFV1 stream requires a version 3 configuration record and matching coded dimensions.");
            }
            return new MatroskaVideoWriter(destination, track.StreamIndex, format, configuration.ExtraData, allocator);
        }
    }
}
