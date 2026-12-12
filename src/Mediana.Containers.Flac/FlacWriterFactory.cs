// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Flac
{
    /// <summary>Writes a single native FLAC stream from encoded FLAC frame packets.</summary>
    public class FlacWriterFactory : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.flac.writer";
        public string FormatId => "flac";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite || destination.CanSeek && destination.Position != destination.Length)
            {
                throw new ArgumentException("Native FLAC requires a writable destination positioned at its end when seekable.", nameof(destination));
            }
            if (streams.Count != 1 || streams[0].Kind != MediaKind.Audio || streams[0].CodecId != FlacConfiguration.CodecId)
            {
                throw new NotSupportedException("The native FLAC writer accepts a single FLAC audio stream.");
            }
            EncodedStreamInfo stream = streams[0];
            StreamFormats.FlacFrame.Require(stream.Format);
            FlacConfiguration configuration = FlacConfiguration.ReadStreamInfo(stream.Configuration.Span);
            return new FlacWriter(destination, stream, configuration);
        }
    }
}
