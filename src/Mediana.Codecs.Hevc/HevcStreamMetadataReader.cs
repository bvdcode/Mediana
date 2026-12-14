// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Hevc
{
    /// <summary>Inspects opening HEVC sequence parameter sets from the decoder configuration or Annex B stream.</summary>
    public class HevcStreamMetadataReader : IStreamMetadataReader
    {
        private readonly MediaValidationMode validationMode;
        private readonly Action<string>? warningHandler;

        public HevcStreamMetadataReader() : this(MediaValidationMode.Strict) { }

        public HevcStreamMetadataReader(MediaValidationMode validationMode, Action<string>? warningHandler = null)
        {
            if (!Enum.IsDefined(validationMode)) { throw new ArgumentOutOfRangeException(nameof(validationMode)); }
            this.validationMode = validationMode;
            this.warningHandler = warningHandler;
        }

        public string ImplementationId => "mediana.hevc.metadata";
        public string CodecId => HevcDecoderConfiguration.CodecId;

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Format == StreamFormats.HevcAnnexB)
            {
                SequenceParameters sequence = SequenceParameters.Read(new(stream.Configuration), int.MaxValue, validationMode);
                Report(sequence.CompatibilityNotices);
                return new VideoStreamMetadata([Describe(sequence, sequence.Level)]);
            }
            if (stream.Format == StreamFormats.HevcAnnexBAccessUnit)
            {
                HevcConfiguration opening = HevcConfiguration.ReadAccessUnits(stream, new() { ValidationMode = validationMode });
                if (opening.Sequences.Count == 0)
                {
                    return null;
                }
                List<VideoStreamConfiguration> descriptions = [];
                foreach (SequenceParameters sequence in opening.Sequences.Values)
                {
                    Report(sequence.CompatibilityNotices);
                    descriptions.Add(Describe(sequence, sequence.Level));
                }
                return new VideoStreamMetadata(descriptions);
            }
            if (stream.Format != StreamFormats.Hevc) { return null; }
            HevcDecoderConfiguration record = HevcDecoderConfiguration.Read(stream.Configuration);
            if (record.ProfileSpace != 0 || !HevcSyntax.IsSupportedProfile(record.Profile, validationMode)) { return null; }
            List<VideoStreamConfiguration> configurations = [];
            HevcCompatibilityNotice notices = HevcCompatibilityNotice.None;
            foreach (ReadOnlyMemory<byte> nal in record.EnumerateLayerUnits(type: 33, layer: 0))
            {
                SequenceParameters sequence = SequenceParameters.Read(new(nal), int.MaxValue, validationMode);
                notices |= sequence.CompatibilityNotices;
                configurations.Add(Describe(sequence, record.Level));
            }
            Report(notices);
            return configurations.Count == 0 ? null : new VideoStreamMetadata(configurations);
        }

        private void Report(HevcCompatibilityNotice notices)
        {
            if (warningHandler is not null) { HevcSyntax.ReportCompatibilityNotices(notices, warningHandler); }
        }

        private static VideoStreamConfiguration Describe(SequenceParameters sequence, int levelIdc)
        {
            VideoChromaSampling chroma = sequence.ChromaFormat switch
            {
                0 => VideoChromaSampling.Monochrome,
                1 => VideoChromaSampling.Sampling420,
                2 => VideoChromaSampling.Sampling422,
                3 => VideoChromaSampling.Sampling444,
                _ => throw new InvalidDataException("Invalid HEVC chroma sampling.")
            };
            string profile = sequence.Profile switch
            {
                0 => "Unspecified",
                1 => "Main",
                2 => "Main 10",
                3 => "Main Still Picture",
                4 => "Range Extensions",
                5 => "High Throughput",
                _ => string.Concat("Profile ", sequence.Profile.ToString(CultureInfo.InvariantCulture))
            };
            string? level = levelIdc != 0 ? (levelIdc / 30m).ToString("0.#", CultureInfo.InvariantCulture) : null;
            return new(sequence.VisibleWidth, sequence.VisibleHeight, chroma, sequence.LumaBitDepth,
                chroma == VideoChromaSampling.Monochrome ? null : sequence.ChromaBitDepth,
                sampleAspectRatio: sequence.Video.AspectRatio, color: HevcVideoFormat.ReadColor(sequence))
            {
                CodecProfile = new(profile, level),
                PixelFormat = sequence.PixelFormat
            };
        }
    }
}
