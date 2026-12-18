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
        internal static Av1Configuration Read(EncodedStreamInfo stream, int operatingPointIndex = 0) =>
            Read(stream, operatingPointIndex, out string? reason) ?? throw new NotSupportedException(reason);

        internal static Av1Configuration? Read(EncodedStreamInfo stream, int operatingPointIndex, out string? reason)
        {
            if (stream.Format == StreamFormats.Av1InBand)
            {
                if (!stream.Configuration.IsEmpty)
                {
                    throw new InvalidDataException("The AV1 in-band stream requires no separate configuration.");
                }
                reason = null;
                return new(null, false, 0, 0, false, HasConfigurationRecord: false, OperatingPointIndex: operatingPointIndex);
            }
            if (stream.Format == StreamFormats.Av1Elementary)
            {
                if (Av1SequenceHeader.Parse(stream.Configuration.Span, operatingPointIndex, out reason) is not Av1SequenceHeader header)
                {
                    return null;
                }
                return new(header, header.Monochrome, header.ChromaPosition, header.Tools.Level, header.Tools.Tier,
                    header.BitDepth, HasConfigurationRecord: false, OperatingPointIndex: operatingPointIndex, Profile: header.Profile,
                    FullChromaWidth: header.FullChromaWidth, FullChromaHeight: header.FullChromaHeight);
            }
            return Read(stream.Configuration.Span, operatingPointIndex, out reason);
        }

        internal static Av1Configuration Read(ReadOnlySpan<byte> encoded, int operatingPointIndex = 0) =>
            Read(encoded, operatingPointIndex, out string? reason) ?? throw new NotSupportedException(reason);

        private static Av1Configuration? Read(ReadOnlySpan<byte> encoded, int operatingPointIndex, out string? reason)
        {
            Av1CodecConfigurationRecord record = Av1CodecConfigurationRecord.Read(encoded);
            Av1SequenceHeader? sequence = null;
            Av1ObuReader obus = new(encoded[Av1CodecConfigurationRecord.HeaderBytes..], allowImplicitFinalSize: false);
            while (obus.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                if (type == 1)
                {
                    sequence = Av1SequenceHeader.Parse(payload, operatingPointIndex, out reason);
                    if (sequence is null) { return null; }
                }
                else if (type != 5 && type != 15 && type != 0 && type is not (>= 9 and <= 14))
                {
                    reason = "The AV1 configuration contains an unsupported non-metadata OBU.";
                    return null;
                }
            }
            Av1Configuration configuration = new(sequence, record.Monochrome, record.ChromaPosition, record.Level, record.HighTier, record.BitDepth,
                OperatingPointIndex: operatingPointIndex, Profile: record.Profile, FullChromaWidth: !record.SubsamplingX, FullChromaHeight: !record.SubsamplingY);
            if (sequence is Av1SequenceHeader header)
            {
                configuration.Validate(header);
            }
            reason = null;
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
