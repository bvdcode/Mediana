// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;

namespace Mediana.Codecs.H264
{
    /// <summary>Inspects AVC packet headers without reconstructing pictures.
    /// IDR results validate access-unit boundaries and all supported slice headers,
    /// not residual data or complete macroblock coverage. Each call uses the original configuration plus parameters in that packet.</summary>
    public partial class H264RandomAccessInspector : IRangedRandomAccessInspector
    {
        private const uint Avc3 = 0x33637661;
        private readonly int streamIndex;
        private readonly bool hasCompleteAccessUnits;
        private readonly bool requirePriorOutput;
        private readonly bool requiresInBandParameterSets;
        private readonly H264Configuration configuration;
        private readonly H264DecoderOptions options;

        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default) =>
            IsIdr(packet, cancellationToken);

        public H264RandomAccessInspector(EncodedStreamInfo stream, H264DecoderOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Video || stream.CodecId != "h264")
            {
                throw new NotSupportedException("AVC random access inspection requires an H.264 video stream.");
            }
            this.options = options ?? new();
            this.options.Validate();
            if (stream.Format == StreamFormats.AvcAnnexBAccessUnit)
            {
                configuration = H264AnnexBDecoderFactory.ReadAccessUnitConfiguration(stream, this.options);
            }
            else
            {
                StreamFormats.Avc.Require(stream.Format);
                configuration = H264Configuration.Parse(stream.Configuration.Span, this.options.HeaderLimits);
            }
            streamIndex = stream.StreamIndex;
            requiresInBandParameterSets = stream.CodecFourCc == Avc3;
            hasCompleteAccessUnits = true;
        }

        internal H264RandomAccessInspector(EncodedStreamInfo stream, H264Configuration configuration, H264DecoderOptions options,
            bool requirePriorOutput = false)
        {
            this.configuration = configuration;
            this.options = options;
            streamIndex = stream.StreamIndex;
            hasCompleteAccessUnits = stream.Format.Boundary == EncodedPacketBoundary.AccessUnit;
            this.requirePriorOutput = requirePriorOutput;
            requiresInBandParameterSets = stream.CodecFourCc == Avc3;
        }

        /// <summary>Checks the slice headers of an IDR picture. The container key-frame flag is ignored.
        /// Non-IDR pictures receive only access-unit inspection.</summary>
        public bool IsIdr(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet does not belong to the configured AVC stream.", nameof(packet));
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!hasCompleteAccessUnits) { return false; }
            H264AccessUnit unit = H264AccessUnitReader.Read(packet.Data, configuration, options, cancellationToken);
            if (unit.Slices.Count == 0 || H264Nal.Type(unit.Slices[0].Span) != 5)
            {
                return false;
            }
            IReadOnlyList<H264SliceRegion> slices = H264SliceHeaders.Read(unit, options, cancellationToken);
            H264SliceHeader primary = slices[0].Header;
            ValidateAuxiliaryHeader(unit, primary, cancellationToken);
            return !requirePriorOutput || primary is { NoOutputOfPriorPictures: false, Sequence.FrameMbsOnly: true };
        }

        private void ValidateAuxiliaryHeader(H264AccessUnit unit, H264SliceHeader primary, CancellationToken cancellationToken)
        {
            if (H264AuxiliaryDecoder.GetExtension(unit, primary) is H264SequenceExtension extension)
            {
                H264SequenceParameterSet sequence = H264AuxiliaryDecoder.CreateMonochromeSequence(primary.Sequence, extension.BitDepth);
                _ = H264SliceHeaders.ReadAuxiliary(unit, primary, sequence, options, cancellationToken);
            }
        }
    }
}
