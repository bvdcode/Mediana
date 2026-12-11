// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1
{
    internal readonly record struct Av1Configuration(Av1SequenceHeader? Sequence, bool Monochrome, int ChromaPosition, int Level, bool Tier,
        int BitDepth = 8, bool HasConfigurationRecord = true, int OperatingPointIndex = 0, int Profile = 0,
        bool FullChromaWidth = false, bool FullChromaHeight = false)
    {
        internal static Av1Configuration Read(EncodedStreamInfo stream, int operatingPointIndex = 0)
        {
            if (stream.Format == StreamFormats.Av1InBand)
            {
                if (!stream.Configuration.IsEmpty)
                {
                    throw new InvalidDataException("The AV1 in-band stream requires no separate configuration.");
                }
                return new(null, false, 0, 0, false, HasConfigurationRecord: false, OperatingPointIndex: operatingPointIndex);
            }
            if (stream.Format == StreamFormats.Av1Elementary)
            {
                Av1SequenceHeader header = Av1SequenceHeader.Parse(stream.Configuration.Span, operatingPointIndex);
                return new(header, header.Monochrome, header.ChromaPosition, header.Tools.Level, header.Tools.Tier,
                    header.BitDepth, HasConfigurationRecord: false, OperatingPointIndex: operatingPointIndex, Profile: header.Profile,
                    FullChromaWidth: header.FullChromaWidth, FullChromaHeight: header.FullChromaHeight);
            }
            return Read(stream.Configuration.Span, operatingPointIndex);
        }

        internal static Av1Configuration Read(ReadOnlySpan<byte> encoded, int operatingPointIndex = 0)
        {
            Av1CodecConfigurationRecord record = Av1CodecConfigurationRecord.Read(encoded);
            Av1SequenceHeader? sequence = null;
            Av1ObuReader obus = new(encoded[Av1CodecConfigurationRecord.HeaderBytes..], allowImplicitFinalSize: false);
            int count = 0;
            while (obus.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                if (type == 1)
                {
                    if (count != 0)
                    {
                        throw new InvalidDataException("The AV1 configuration sequence header must be its first and only sequence OBU.");
                    }
                    sequence = Av1SequenceHeader.Parse(payload, operatingPointIndex);
                }
                else if (type != 5 && type != 15 && type != 0 && type is not (>= 9 and <= 14))
                {
                    throw new NotSupportedException("The AV1 configuration contains an unsupported non-metadata OBU.");
                }
                count++;
            }
            Av1Configuration configuration = new(sequence, record.Monochrome, record.ChromaPosition, record.Level, record.HighTier, record.BitDepth,
                OperatingPointIndex: operatingPointIndex, Profile: record.Profile, FullChromaWidth: !record.SubsamplingX, FullChromaHeight: !record.SubsamplingY);
            if (sequence is Av1SequenceHeader header)
            {
                configuration.Validate(header);
            }
            return configuration;
        }

        internal void Validate(Av1SequenceHeader sequence)
        {
            if (HasConfigurationRecord && (sequence.Profile != Profile || sequence.BitDepth != BitDepth || sequence.Monochrome != Monochrome ||
                sequence.ChromaPosition != ChromaPosition || sequence.Tools.Level != Level || sequence.Tools.Tier != Tier ||
                sequence.FullChromaWidth != FullChromaWidth || sequence.FullChromaHeight != FullChromaHeight))
            {
                throw new InvalidDataException("The AV1 sequence header does not match its codec configuration record.");
            }
        }
    }
}
