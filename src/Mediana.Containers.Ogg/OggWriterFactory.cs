// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Security.Cryptography;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Ogg
{
    /// <summary>Streams a single FLAC logical stream. Supply a serial number when repeatable Ogg bytes are required.</summary>
    public class OggWriterFactory(uint? serialNumber = null) : IContainerWriterFactory
    {
        public string ImplementationId => "mediana.ogg.writer";
        public string FormatId => "ogg";

        public IContainerWriter Create(Stream destination, IReadOnlyList<EncodedStreamInfo> streams, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(destination);
            ArgumentNullException.ThrowIfNull(streams);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!destination.CanWrite) { throw new ArgumentException("The Ogg destination must be writable.", nameof(destination)); }
            if (streams.Count != 1 || streams[0].Kind != MediaKind.Audio || streams[0].CodecId != FlacConfiguration.CodecId)
            {
                throw new NotSupportedException("The Ogg writer accepts a single FLAC audio stream.");
            }
            EncodedStreamInfo stream = streams[0];
            StreamFormats.FlacFrame.Require(stream.Format);
            FlacConfiguration configuration = FlacConfiguration.ReadStreamInfo(stream.Configuration.Span);
            uint number = serialNumber ?? ReadSerial();
            return new OggFlacWriter(stream, configuration, new OggPageWriter(destination, number, allocator));
        }

        private static uint ReadSerial()
        {
            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            RandomNumberGenerator.Fill(bytes);
            return BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        }
    }
}
