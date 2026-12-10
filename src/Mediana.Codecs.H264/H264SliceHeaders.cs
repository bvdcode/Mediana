// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264SliceHeaders
    {
        public static IReadOnlyList<H264SliceRegion> Read(H264AccessUnit unit, H264DecoderOptions options,
            CancellationToken cancellationToken) =>
            Read(unit.Slices, unit.Configuration, options, cancellationToken);

        public static IReadOnlyList<H264SliceRegion> ReadAuxiliary(H264AccessUnit unit, H264SliceHeader primary,
            H264SequenceParameterSet sequence, H264DecoderOptions options, CancellationToken cancellationToken)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> source = unit.AuxiliarySlices
                ?? throw new InvalidDataException("The H.264 access unit is missing its declared auxiliary picture.");
            IReadOnlyList<H264SliceRegion> slices = Read(source, unit.Configuration, options, cancellationToken, sequence, primary.IsIdr);
            H264SliceHeader first = slices[0].Header;
            if (first.Structure != primary.Structure || first.IdrPictureId != primary.IdrPictureId ||
                (first.ReferenceIndicator == 0) != (primary.ReferenceIndicator == 0) ||
                first.Layout.MacroblockCount != primary.Layout.MacroblockCount)
            {
                throw new InvalidDataException("The H.264 auxiliary picture does not match the structure of its primary picture.");
            }
            return slices;
        }

        private static IReadOnlyList<H264SliceRegion> Read(IReadOnlyList<ReadOnlyMemory<byte>> source, H264Configuration configuration,
            H264DecoderOptions options, CancellationToken cancellationToken, H264SequenceParameterSet? auxiliarySequence = null, bool auxiliaryIdr = false)
        {
            List<H264SliceRegion> slices = [];
            H264SliceHeader? first = null;
            H264SliceHeader? previous = null;
            ReadOnlyMemory<byte> previousPayload = default;
            H264BitReaderCheckpoint previousCheckpoint = default;
            H264SliceKind? requiredKind = null;
            bool mixedKinds = false;
            foreach (ReadOnlyMemory<byte> nal in source)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int type = H264Nal.Type(nal.Span);
                H264BitReader bits = H264Nal.Payload(nal.Span, type);
                byte headerByte = nal.Span[0];
                if (auxiliarySequence is not null)
                {
                    headerByte = (byte)((headerByte & 0xe0) | (auxiliaryIdr ? 5 : 1));
                }
                H264SliceHeader header = H264SliceHeaderReader.Read(ref bits, configuration, headerByte, options.MaxReferenceOperations, auxiliarySequence);
                if ((!header.Sequence.AllowsArbitrarySliceOrder || header.Picture.Cabac) &&
                    (previous is null ? header.FirstMacroblock != 0 : header.FirstMacroblock <= previous.FirstMacroblock))
                {
                    throw new InvalidDataException("The H.264 profile requires slices in increasing macroblock order.");
                }
                if (first is not null)
                {
                    ValidatePicture(first, header);
                    mixedKinds |= first.Kind != header.Kind;
                }
                if (header.AllSlicesSameKind)
                {
                    requiredKind = header.Kind;
                }
                if (requiredKind is not null && (mixedKinds || requiredKind != header.Kind))
                {
                    throw new InvalidDataException("The H.264 picture violates its same-slice-type declaration.");
                }
                first ??= header;
                if (previous is not null)
                {
                    slices.Add(new H264SliceRegion(previous, header.FirstMacroblock, previousPayload, previousCheckpoint));
                }
                previous = header;
                previousPayload = nal[1..];
                previousCheckpoint = bits.CreateCheckpoint();
            }
            if (previous is not null)
            {
                slices.Add(new H264SliceRegion(previous, previous.Layout.MacroblockCount, previousPayload, previousCheckpoint));
            }
            return slices;
        }

        private static void ValidatePicture(H264SliceHeader first, H264SliceHeader next)
        {
            if (!IsSamePicture(first, next) || first.SliceGroupChangeCycle != next.SliceGroupChangeCycle)
            {
                throw new InvalidDataException("The AVC packet contains slices from different primary coded pictures.");
            }
            if (first.NoOutputOfPriorPictures != next.NoOutputOfPriorPictures || first.LongTermReference != next.LongTermReference ||
                first.AdaptiveMarking != next.AdaptiveMarking || !first.MemoryOperations.SequenceEqual(next.MemoryOperations))
            {
                throw new InvalidDataException("H.264 reference marking must agree across all slices of a picture.");
            }
        }

        internal static bool IsSamePicture(H264SliceHeader first, H264SliceHeader next) =>
            first.Structure == next.Structure && first.FrameNumber == next.FrameNumber && first.Picture.Id == next.Picture.Id &&
            first.IsIdr == next.IsIdr && first.IdrPictureId == next.IdrPictureId && (first.ReferenceIndicator == 0) == (next.ReferenceIndicator == 0) &&
            first.PictureOrderLsb == next.PictureOrderLsb && first.DeltaPictureOrderBottom == next.DeltaPictureOrderBottom &&
            first.DeltaPictureOrder0 == next.DeltaPictureOrder0 && first.DeltaPictureOrder1 == next.DeltaPictureOrder1;
    }
}
