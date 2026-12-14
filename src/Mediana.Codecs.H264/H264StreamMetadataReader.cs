// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Core.Metadata;

namespace Mediana.Codecs.H264
{
    /// <summary>Reads all opening AVC SPS descriptions without I/O, picture allocation or decoder creation.
    /// Checks avcC structure and PPS identities/references, without parsing complete PPS reconstruction syntax.</summary>
    public class H264StreamMetadataReader : IStreamMetadataReader
    {
        private readonly H264MetadataOptions options;

        public H264StreamMetadataReader(H264MetadataOptions? options = null)
        {
            this.options = options ?? new H264MetadataOptions();
            this.options.Validate();
        }

        public string ImplementationId => "mediana.h264.metadata";
        public string CodecId => "h264";

        private H264SequenceParameterSet ReadSequence(ReadOnlySpan<byte> nal)
        {
            H264SequenceParameterSet sequence = H264SequenceParser.Parse(nal, null, out _, options.ValidationMode, out bool padding);
            if (padding)
            {
                options.WarningHandler?.Invoke(H264SequenceParser.PaddingWarning);
            }
            if (options.ValidationMode == MediaValidationMode.Strict)
            {
                H264PictureBufferLimits.Read(sequence, options.ValidationMode);
            }
            else if (options.WarningHandler is not null && H264PictureBufferLimits.UnderstatesBuffer(sequence))
            {
                options.WarningHandler($"H.264 level_idc {sequence.Level} understates the decoded picture buffer for the coded {sequence.CodedWidth}x{sequence.CodedHeight} picture.");
            }
            return sequence;
        }

        public StreamMetadata? Read(EncodedStreamInfo stream)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != CodecId)
            {
                throw new ArgumentException("The stream is not H.264 video.", nameof(stream));
            }
            if (stream.Format == StreamFormats.AvcAnnexB)
            {
                if (stream.Configuration.IsEmpty) { return null; }
                if (stream.Configuration.Length > options.MaxParameterSetBytes)
                {
                    throw new NotSupportedException("The AVC sequence parameter set exceeds its configured byte limit.");
                }
                ReadOnlySpan<byte> nal = stream.Configuration.Span;
                H264BitReader prefix = H264Nal.Payload(nal, 7);
                return H264SequenceParser.IsSupportedProfile((int)prefix.ReadBits(8))
                    ? new VideoStreamMetadata([new H264SequenceMetadata(ReadSequence(nal))])
                    : null;
            }
            if (stream.Format == StreamFormats.AvcAnnexBAccessUnit)
            {
                if (stream.Configuration.IsEmpty)
                {
                    return null;
                }
            }
            else
            {
                StreamFormats.Avc.Require(stream.Format);
            }
            H264ConfigurationRecord record = new(stream.Configuration.Span, options.MaxConfigurationBytes, options.MaxParameterSetBytes);
            Dictionary<int, H264SequenceParameterSet> sequences = [];
            for (int index = 0; index < record.SequenceCount; index++)
            {
                ReadOnlySpan<byte> nal = record.ReadNal();
                H264BitReader prefix = H264Nal.Payload(nal, 7);
                if (!H264SequenceParser.IsSupportedProfile((int)prefix.ReadBits(8)))
                {
                    return null;
                }
                H264SequenceParameterSet sequence = ReadSequence(nal);
                if (!sequences.TryAdd(sequence.Id, sequence))
                {
                    throw new InvalidDataException("The AVC sequence parameter identifier is duplicated.");
                }
            }
            int pictureCount = record.ReadPictureCount();
            HashSet<int> pictures = [];
            for (int index = 0; index < pictureCount; index++)
            {
                H264BitReader bits = H264Nal.Payload(record.ReadNal(), 8);
                int id = H264PictureParser.ReadIdentity(ref bits, sequences).Id;
                if (!pictures.Add(id))
                {
                    throw new InvalidDataException("The AVC picture parameter identifier is duplicated.");
                }
            }
            int extensionCount = record.ReadSequenceExtensionCount();
            Dictionary<int, H264SequenceExtension> extensions = [];
            for (int index = 0; index < extensionCount; index++)
            {
                H264SequenceExtension extension = H264SequenceExtension.Parse(record.ReadNal());
                if (!sequences.ContainsKey(extension.SequenceId) || !extensions.TryAdd(extension.SequenceId, extension))
                {
                    throw new InvalidDataException("The AVC sequence extension must refer to a unique opening sequence parameter set.");
                }
            }
            record.Finish();
            if (sequences.Count == 0 || pictures.Count == 0)
            {
                throw new InvalidDataException("The AVC configuration is incomplete.");
            }
            return new VideoStreamMetadata(sequences.Values.OrderBy(sequence => sequence.Id)
                .Select(sequence => new H264SequenceMetadata(sequence, extensions.GetValueOrDefault(sequence.Id))));
        }
    }
}
