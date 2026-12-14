// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Collections.ObjectModel;
using Mediana.Core;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Hevc
{
    internal class HevcConfiguration
    {
        private readonly IReadOnlyDictionary<int, ReadOnlyMemory<byte>> rawPictures;
        private readonly IReadOnlyDictionary<int, int> sequenceLengths;

        private HevcConfiguration(int lengthSize, Dictionary<int, SequenceParameters> sequences,
            Dictionary<int, ReadOnlyMemory<byte>> rawPictures, Dictionary<int, int> sequenceLengths, HevcDecoderOptions options)
        {
            LengthSize = lengthSize;
            Sequences = new ReadOnlyDictionary<int, SequenceParameters>(sequences);
            this.rawPictures = new ReadOnlyDictionary<int, ReadOnlyMemory<byte>>(rawPictures);
            this.sequenceLengths = new ReadOnlyDictionary<int, int>(sequenceLengths);
            long totalBytes = sequenceLengths.Values.Sum(length => (long)length) + rawPictures.Values.Sum(value => (long)value.Length);
            if (totalBytes > options.MaxConfigurationBytes) { throw new NotSupportedException("HEVC parameter sets exceed their configured byte limit."); }
            Dictionary<int, PictureParameters> pictures = [];
            foreach (ReadOnlyMemory<byte> bytes in rawPictures.Values)
            {
                PictureParameters picture = PictureParameters.Read(new(bytes), Sequences, options.ValidationMode);
                pictures.Add(picture.Id, picture);
            }
            Pictures = new ReadOnlyDictionary<int, PictureParameters>(pictures);
        }

        public int LengthSize { get; }
        public IReadOnlyDictionary<int, SequenceParameters> Sequences { get; }
        public IReadOnlyDictionary<int, PictureParameters> Pictures { get; }

        public static HevcConfiguration ReadAnnexB(ReadOnlyMemory<byte> openingSequence, HevcDecoderOptions options)
        {
            if (openingSequence.Length > options.MaxConfigurationBytes)
            {
                throw new NotSupportedException("HEVC configuration exceeds its configured byte limit.");
            }
            SequenceParameters sequence = SequenceParameters.Read(new(openingSequence), options.MaxPicturePixels, options.ValidationMode);
            return new(0, new() { [sequence.Id] = sequence }, [], new() { [sequence.Id] = openingSequence.Length }, options);
        }

        public static HevcConfiguration ReadAccessUnits(EncodedStreamInfo stream, HevcDecoderOptions options)
        {
            if (stream.Format != StreamFormats.HevcAnnexBAccessUnit)
            {
                StreamFormats.Hevc.Require(stream.Format);
                return Read(stream.Configuration, options);
            }
            if (stream.Configuration.Length > options.MaxConfigurationBytes)
            {
                throw new NotSupportedException("HEVC configuration exceeds its configured byte limit.");
            }

            List<ReadOnlyMemory<byte>> sequences = [];
            List<ReadOnlyMemory<byte>> pictures = [];
            HevcNalUnitReader reader = new(stream.Configuration, 0);
            while (reader.TryRead(out HevcNalHeader header, out ReadOnlyMemory<byte> unit))
            {
                if (header.Type is not (32 or 33 or 34 or 39 or 40))
                {
                    throw new InvalidDataException("Unexpected NAL unit in HEVC Annex B configuration.");
                }
                if (!header.IsBaseLayer)
                {
                    continue;
                }
                if (header.Type == 33)
                {
                    sequences.Add(unit);
                }
                if (header.Type == 34)
                {
                    pictures.Add(unit);
                }
            }
            return ReadParameterSets(0, sequences, pictures, options);
        }

        public static HevcConfiguration Read(ReadOnlyMemory<byte> data, HevcDecoderOptions options)
        {
            options.Validate();
            if (data.Length > options.MaxConfigurationBytes) { throw new NotSupportedException("HEVC configuration exceeds its configured byte limit."); }
            HevcDecoderConfiguration configuration = HevcDecoderConfiguration.Read(data);
            return ReadParameterSets(configuration.LengthSize, configuration.EnumerateLayerUnits(type: 33, layer: 0),
                configuration.EnumerateLayerUnits(type: 34, layer: 0), options);
        }

        private static HevcConfiguration ReadParameterSets(int lengthSize, IEnumerable<ReadOnlyMemory<byte>> sequenceUnits,
            IEnumerable<ReadOnlyMemory<byte>> pictureUnits, HevcDecoderOptions options)
        {
            Dictionary<int, SequenceParameters> sequences = [];
            Dictionary<int, int> sequenceLengths = [];
            Dictionary<int, ReadOnlyMemory<byte>> rawPictures = [];
            foreach (ReadOnlyMemory<byte> bytes in sequenceUnits)
            {
                SequenceParameters sequence = SequenceParameters.Read(new(bytes), options.MaxPicturePixels, options.ValidationMode);
                if (!sequences.TryAdd(sequence.Id, sequence)) { throw new InvalidDataException("Duplicate HEVC SPS identifier."); }
                sequenceLengths.Add(sequence.Id, bytes.Length);
            }
            foreach (ReadOnlyMemory<byte> bytes in pictureUnits)
            {
                PictureParameters picture = PictureParameters.Read(new(bytes), sequences, options.ValidationMode);
                if (!rawPictures.TryAdd(picture.Id, bytes.ToArray())) { throw new InvalidDataException("Duplicate HEVC PPS identifier."); }
            }
            return new(lengthSize, sequences, rawPictures, sequenceLengths, options);
        }

        public HevcConfiguration WithParameter(NalPayload nal, HevcDecoderOptions options)
        {
            Dictionary<int, SequenceParameters> sequences = new(Sequences);
            Dictionary<int, ReadOnlyMemory<byte>> updated = new(rawPictures);
            Dictionary<int, int> lengths = new(sequenceLengths);
            switch (nal.Type)
            {
                case 33:
                    SequenceParameters sequence = SequenceParameters.Read(nal, options.MaxPicturePixels, options.ValidationMode);
                    sequences[sequence.Id] = sequence; lengths[sequence.Id] = nal.Encoded.Length; break;
                case 34:
                    PictureParameters picture = PictureParameters.Read(nal, sequences, options.ValidationMode);
                    updated[picture.Id] = nal.Encoded.ToArray(); break;
                default: throw new InvalidDataException("Expected an HEVC SPS or PPS.");
            }
            return new(LengthSize, sequences, updated, lengths, options);
        }

        public string? GetUnsupportedReason(bool requirePictureParameters = true)
        {
            if (requirePictureParameters && (Sequences.Count == 0 || Pictures.Count == 0))
            {
                return "HEVC video requires sequence and picture parameter sets.";
            }
            foreach (SequenceParameters sequence in Sequences.Values)
            {
                if (sequence.PixelFormat is null) { return "The HEVC sample layout is not supported."; }
                if (HevcVideoFormat.HasDifferentFieldChromaLocations(sequence))
                { return "Different top and bottom chroma locations are not represented in progressive HEVC video output."; }
            }
            return null;
        }
    }
}
