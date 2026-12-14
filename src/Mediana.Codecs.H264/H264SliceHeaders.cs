// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264SliceHeaders
    {
        public static IReadOnlyList<H264SliceRegion> Read(H264AccessUnit unit, H264DecoderOptions options,
            CancellationToken cancellationToken) =>
            Read(unit, options, cancellationToken, out _);

        public static IReadOnlyList<H264SliceRegion> Read(H264AccessUnit unit, H264DecoderOptions options,
            CancellationToken cancellationToken, out H264ColourPlaneSlices? colourPlanes) =>
            Read(unit.Slices, unit.Configuration, options, cancellationToken, out colourPlanes);

        public static IReadOnlyList<H264SliceRegion> ReadAuxiliary(H264AccessUnit unit, H264SliceHeader primary,
            H264SequenceParameterSet sequence, H264DecoderOptions options, CancellationToken cancellationToken)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> source = unit.AuxiliarySlices
                ?? throw new InvalidDataException("The H.264 access unit is missing its declared auxiliary picture.");
            IReadOnlyList<H264SliceRegion> slices = Read(source, unit.Configuration, options, cancellationToken, out _, sequence, primary.IsIdr);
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
            H264DecoderOptions options, CancellationToken cancellationToken, out H264ColourPlaneSlices? colourPlanes,
            H264SequenceParameterSet? auxiliarySequence = null, bool auxiliaryIdr = false)
        {
            H264PlaneSliceBuilder primary = new();
            H264PlaneSliceBuilder[]? extra = null;
            H264SliceHeader? first = null;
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
                if (header.ColourPlaneId == 0)
                {
                    primary.Append(header, nal[1..], bits.CreateCheckpoint());
                }
                else
                {
                    extra ??= new H264PlaneSliceBuilder[2];
                    extra[header.ColourPlaneId - 1].Append(header, nal[1..], bits.CreateCheckpoint());
                }
            }
            colourPlanes = null;
            if (first is { Sequence.SeparateColourPlane: true })
            {
                if (extra is null)
                {
                    throw new InvalidDataException("The H.264 picture lacks separate colour planes.");
                }
                colourPlanes = new H264ColourPlaneSlices(extra[0].Complete(), extra[1].Complete());
            }
            return primary.Complete();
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
