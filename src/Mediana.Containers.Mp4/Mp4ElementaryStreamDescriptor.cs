// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Video;

namespace Mediana.Containers.Mp4
{
    internal struct Mp4ElementaryStreamDescriptor(MediaValidationMode validationMode)
    {
        private const int DecoderHeaderBytes = 13;

        public bool RecoveredLength { get; private set; }

        public (string CodecId, ReadOnlyMemory<byte> Configuration) ReadAudioConfiguration(ReadOnlyMemory<byte> data)
        {
            ReadOnlyMemory<byte> decoder = ReadDecoderDescriptor(data);
            if ((decoder.Span[1] >> 2) != 5)
            {
                throw new NotSupportedException("The MP4 elementary stream descriptor is not audio.");
            }
            switch (decoder.Span[0])
            {
                case 0x69:
                case 0x6b:
                    ReadOnlyMemory<byte>? specific = Find(decoder[DecoderHeaderBytes..], 5, required: false);
                    if (specific.HasValue && !specific.Value.IsEmpty)
                    {
                        throw new NotSupportedException("MP4 MPEG audio decoder-specific configuration is not supported.");
                    }
                    return ("mp3", ReadOnlyMemory<byte>.Empty);
                case 0x40:
                    break;
                default:
                    throw new NotSupportedException("The MP4 audio object type indication is not supported.");
            }
            ReadOnlyMemory<byte> configuration = Find(decoder[DecoderHeaderBytes..], 5);
            if (configuration.Length < 2)
            {
                throw new InvalidDataException("The MP4 audio configuration is truncated.");
            }
            int objectType = configuration.Span[0] >> 3;
            if (objectType is not (2 or 5 or 29))
            {
                throw new NotSupportedException($"MPEG-4 audio object type {objectType} is not supported.");
            }
            return ("aac", configuration);
        }

        public ReadOnlyMemory<byte> ReadVisualConfiguration(ReadOnlyMemory<byte> data)
        {
            ReadOnlyMemory<byte> decoder = ReadDecoderDescriptor(data);
            if (decoder.Span[0] != 0x20 || (decoder.Span[1] >> 2) != 4)
            {
                throw new NotSupportedException("The MP4 elementary stream descriptor is not MPEG-4 Visual.");
            }
            ReadOnlyMemory<byte> configuration = Find(decoder[DecoderHeaderBytes..], 5);
            _ = Mpeg4VisualConfiguration.Read(configuration.Span);
            return configuration;
        }

        private ReadOnlyMemory<byte> ReadDecoderDescriptor(ReadOnlyMemory<byte> data)
        {
            Mp4Binary.FullBox(data.Span);
            ReadOnlyMemory<byte> elementary = Find(data[4..], 3);
            Mp4Binary.Range(elementary.Span, 0, 3);
            int offset = 3;
            byte flags = elementary.Span[2];
            if ((flags & 0x80) != 0)
            {
                offset += 2;
            }
            if ((flags & 0x40) != 0)
            {
                offset += 1 + Mp4Binary.Range(elementary.Span, offset, 1)[0];
            }
            if ((flags & 0x20) != 0)
            {
                offset += 2;
            }
            Mp4Binary.Range(elementary.Span, 0, offset);
            ReadOnlyMemory<byte> decoder = Find(elementary[offset..], 4);
            Mp4Binary.Range(decoder.Span, 0, DecoderHeaderBytes);
            return decoder;
        }

        private ReadOnlyMemory<byte> Find(ReadOnlyMemory<byte> data, byte expectedTag) =>
            Find(data, expectedTag, required: true)!.Value;

        private ReadOnlyMemory<byte>? Find(ReadOnlyMemory<byte> data, byte expectedTag, bool required)
        {
            ReadOnlyMemory<byte>? found = null;
            int offset = 0;
            while (offset < data.Length)
            {
                byte tag = data.Span[offset++];
                int length = ReadLength(data.Span, ref offset, tag);
                if (length > data.Length - offset)
                {
                    // ES_Descriptor and DecoderConfigDescriptor wrap independently sized child descriptors.
                    if (tag != expectedTag || tag is not (3 or 4) || !validationMode.AllowsRecovery())
                    {
                        throw new InvalidDataException($"MP4 descriptor 0x{tag:X2} declares {length} bytes with {data.Length - offset} remaining.");
                    }
                    length = data.Length - offset;
                    RecoveredLength = true;
                }
                if (tag == expectedTag)
                {
                    if (found is not null)
                    {
                        throw new InvalidDataException("An MP4 elementary stream descriptor is duplicated.");
                    }
                    if (tag == 4)
                    {
                        length = DecoderConfigLength(data.Span[offset..], length);
                    }
                    found = data.Slice(offset, length);
                }
                offset += length;
            }
            if (required && found is null)
            {
                throw new InvalidDataException($"The required MP4 descriptor {expectedTag} is missing.");
            }
            return found;
        }

        // SLConfigDescriptor is a sibling of DecoderConfigDescriptor in ES_Descriptor.
        private int DecoderConfigLength(ReadOnlySpan<byte> parent, int declaredLength)
        {
            ReadOnlySpan<byte> decoder = parent[..declaredLength];
            int offset = DecoderHeaderBytes;
            while (offset < decoder.Length)
            {
                int start = offset;
                byte tag = decoder[offset++];
                if (tag == 6)
                {
                    int slLength = ReadLength(parent, ref offset, tag);
                    if (slLength == 0 || slLength > parent.Length - offset || !validationMode.AllowsRecovery())
                    {
                        throw new InvalidDataException("An MP4 decoder configuration overlaps its SL configuration descriptor.");
                    }
                    RecoveredLength = true;
                    return start;
                }
                int length = ReadLength(decoder, ref offset, tag);
                if (length > decoder.Length - offset)
                {
                    throw new InvalidDataException($"MP4 descriptor 0x{tag:X2} declares {length} bytes with {decoder.Length - offset} remaining.");
                }
                offset += length;
            }
            return declaredLength;
        }

        private static int ReadLength(ReadOnlySpan<byte> data, ref int offset, byte tag)
        {
            int length = 0;
            for (int i = 0; i < 4; i++)
            {
                if (offset == data.Length)
                {
                    throw new InvalidDataException($"The length of MP4 descriptor 0x{tag:X2} is truncated.");
                }
                byte next = data[offset++];
                length = (length << 7) | (next & 0x7f);
                if ((next & 0x80) == 0)
                {
                    return length;
                }
            }
            throw new InvalidDataException("The MP4 descriptor length is invalid.");
        }
    }
}
