// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal static class H264SliceHeaderReader
    {
        public static H264SliceHeader Read(ref H264BitReader bits, H264Configuration configuration, byte nalHeader,
            int maxReferenceOperations = int.MaxValue, H264SequenceParameterSet? auxiliarySequence = null)
        {
            ReadCore(ref bits, configuration, nalHeader, maxReferenceOperations, auxiliarySequence, decode: true,
                out H264SliceHeader? header);
            return header ?? throw new InvalidOperationException("The AVC decoder requires a complete slice header.");
        }

        public static H264SliceTiming ReadTiming(ref H264BitReader bits, H264Configuration configuration, byte nalHeader) =>
            ReadCore(ref bits, configuration, nalHeader, int.MaxValue, null, decode: false, out _);

        private static H264SliceTiming ReadCore(ref H264BitReader bits, H264Configuration configuration, byte nalHeader,
            int maxReferenceOperations, H264SequenceParameterSet? auxiliarySequence, bool decode, out H264SliceHeader? header)
        {
            int nalType = nalHeader & 31;
            int referenceIndicator = (nalHeader >> 5) & 3;
            bool idr = nalType == 5;
            if ((nalHeader & 128) != 0 || nalType is not (1 or 5) || (idr && referenceIndicator == 0))
            {
                throw new InvalidDataException("Invalid H.264 slice NAL header.");
            }
            int firstMacroblock = bits.ReadUe();
            int sliceType = bits.ReadUe(9, "slice_type");
            H264SliceKind kind = (sliceType % 5) switch
            {
                0 => H264SliceKind.P,
                1 => H264SliceKind.B,
                2 => H264SliceKind.I,
                3 => H264SliceKind.Sp,
                4 => H264SliceKind.Si,
                _ => throw new InvalidDataException("Invalid H.264 slice type.")
            };
            if (idr && kind != H264SliceKind.I)
            {
                throw new InvalidDataException("An H.264 IDR slice must be an I slice.");
            }
            int pictureId = bits.ReadUe(255, "pic_parameter_set_id");
            if (!configuration.Pictures.TryGetValue(pictureId, out H264PictureParameterSet? picture))
            {
                throw new InvalidDataException("The H.264 slice references an unknown picture parameter set.");
            }
            H264SequenceParameterSet sequence = configuration.Sequences[picture.SequenceId];
            if (auxiliarySequence is not null)
            {
                if (sequence.Id != auxiliarySequence.Id)
                {
                    throw new InvalidDataException("An H.264 auxiliary slice refers to a different sequence than the primary picture.");
                }
                sequence = auxiliarySequence;
            }
            ValidateConfiguration(sequence);
            if (kind is H264SliceKind.Sp or H264SliceKind.Si && (sequence.Profile != 88 || picture.Cabac))
            {
                throw new InvalidDataException("H.264 SP and SI slices require Extended profile with CAVLC.");
            }
            int colourPlaneId = sequence.SeparateColourPlane ? (int)bits.ReadBits(2) : 0;
            if (colourPlaneId > 2)
            {
                throw new InvalidDataException("The H.264 colour_plane_id is outside the range 0 to 2.");
            }
            int frameNumber = (int)bits.ReadBits(sequence.FrameNumberBits);
            H264PictureStructure structure = H264PictureStructure.Frame;
            if (!sequence.FrameMbsOnly && bits.ReadFlag())
            {
                structure = bits.ReadFlag() ? H264PictureStructure.BottomField : H264PictureStructure.TopField;
            }
            H264PictureLayout layout = new(sequence, structure);
            firstMacroblock = layout.FirstMacroblockAddress(firstMacroblock);
            if (idr && frameNumber != 0)
            {
                throw new InvalidDataException("An H.264 IDR picture must have frame_num equal to zero.");
            }
            int? idrPictureId = idr ? bits.ReadUe(65535, "idr_pic_id") : null;
            (int orderLsb, int deltaBottom, int delta0, int delta1) = ReadPictureOrder(ref bits, sequence, picture, layout.IsField);
            if (picture.RedundantPictureCountPresent && bits.ReadUe(127) != 0)
            {
                throw new NotSupportedException("Redundant H.264 slices are not supported.");
            }
            bool directSpatialMotionPrediction = kind == H264SliceKind.B && bits.ReadFlag();
            int activeReferencesL0 = 0;
            int activeReferencesL1 = 0;
            IReadOnlyList<H264ReferenceModification> modifications = [];
            IReadOnlyList<H264ReferenceModification> modificationsL1 = [];
            H264WeightTable? weights = null;
            H264WeightTable? weightsL1 = null;
            if (kind is H264SliceKind.P or H264SliceKind.Sp or H264SliceKind.B)
            {
                bool overrideReferences = bits.ReadFlag();
                activeReferencesL0 = H264ReferenceSyntax.ReadActiveCount(ref bits, picture.DefaultReferencesL0,
                    overrideReferences, layout.IsField);
                if (kind == H264SliceKind.B)
                {
                    activeReferencesL1 = H264ReferenceSyntax.ReadActiveCount(ref bits, picture.DefaultReferencesL1,
                        overrideReferences, layout.IsField);
                }
                modifications = H264ReferenceSyntax.ReadModifications(ref bits, activeReferencesL0,
                    layout.MaximumPictureNumber, layout.IsField, decode);
                if (kind == H264SliceKind.B)
                {
                    modificationsL1 = H264ReferenceSyntax.ReadModifications(ref bits, activeReferencesL1,
                        layout.MaximumPictureNumber, layout.IsField, decode);
                }
                if ((kind is H264SliceKind.P or H264SliceKind.Sp && picture.WeightedPrediction)
                    || (kind == H264SliceKind.B && picture.WeightedBiPrediction == 1))
                {
                    (weights, weightsL1) = H264WeightTable.Read(ref bits, activeReferencesL0, activeReferencesL1,
                        sequence.ChromaArrayType != 0, decode);
                }
            }
            bool resetsReferences = false;
            bool noPriorOutput = false;
            bool longTermReference = false;
            bool adaptiveMarking = false;
            IReadOnlyList<H264MemoryOperation> operations = [];
            if (referenceIndicator != 0)
            {
                if (idr)
                {
                    noPriorOutput = bits.ReadFlag();
                    longTermReference = bits.ReadFlag();
                }
                else
                {
                    adaptiveMarking = bits.ReadFlag();
                    if (adaptiveMarking)
                    {
                        operations = H264ReferenceSyntax.ReadMarking(ref bits, layout.MaximumPictureNumber, maxReferenceOperations,
                            out resetsReferences, layout.IsField, decode);
                    }
                }
            }
            int cabacInitIdc = 0;
            if (picture.Cabac && kind is H264SliceKind.P or H264SliceKind.B)
            {
                cabacInitIdc = bits.ReadUe(2);
            }
            H264Quantizer quantizer = new(sequence.LumaBitDepth);
            int qp = quantizer.FromSyntax(picture.InitialQp + bits.ReadSe(-quantizer.Maximum, quantizer.Maximum));
            bool switchPrediction = false;
            int switchingQp = 0;
            if (kind is H264SliceKind.Sp or H264SliceKind.Si)
            {
                switchPrediction = kind == H264SliceKind.Si || bits.ReadFlag();
                int initial = picture.InitialSwitchingQp;
                switchingQp = initial + bits.ReadSe(-initial, 51 - initial);
            }
            int disableDeblocking = picture.DeblockingControlPresent ? bits.ReadUe(2) : 0;
            int alphaOffset = 0;
            int betaOffset = 0;
            if (picture.DeblockingControlPresent && disableDeblocking != 1)
            {
                alphaOffset = bits.ReadSe(-6, 6) * 2;
                betaOffset = bits.ReadSe(-6, 6) * 2;
            }
            int sliceGroupChangeCycle = picture.SliceGroups?.ReadChangeCycle(ref bits, sequence) ?? 0;
            H264SliceTiming timing = new(sequence, picture, structure, idr, referenceIndicator, firstMacroblock,
                frameNumber, orderLsb, deltaBottom, delta0, delta1, noPriorOutput, resetsReferences);
            header = decode ? new H264SliceHeader(timing)
            {
                Kind = kind,
                AllSlicesSameKind = sliceType >= 5,
                ColourPlaneId = colourPlaneId,
                SliceGroupChangeCycle = sliceGroupChangeCycle,
                IdrPictureId = idrPictureId,
                DirectSpatialMotionPrediction = directSpatialMotionPrediction,
                ActiveReferencesL0 = activeReferencesL0,
                ActiveReferencesL1 = activeReferencesL1,
                ReferenceModifications = modifications,
                ReferenceModificationsL1 = modificationsL1,
                Weights = weights,
                WeightsL1 = weightsL1,
                LongTermReference = longTermReference,
                AdaptiveMarking = adaptiveMarking,
                MemoryOperations = operations,
                CabacInitIdc = cabacInitIdc,
                Qp = qp,
                SwitchPrediction = switchPrediction,
                SwitchingQp = switchingQp,
                DeblockingIdc = disableDeblocking,
                AlphaOffset = alphaOffset,
                BetaOffset = betaOffset
            } : null;
            return timing;
        }

        private static (int Lsb, int DeltaBottom, int Delta0, int Delta1) ReadPictureOrder(ref H264BitReader bits,
            H264SequenceParameterSet sequence, H264PictureParameterSet picture, bool fieldPicture)
        {
            int lsb = 0;
            int deltaBottom = 0;
            int delta0 = 0;
            int delta1 = 0;
            if (sequence.PictureOrderType == 0)
            {
                lsb = (int)bits.ReadBits(sequence.PictureOrderBits);
                if (picture.BottomFieldPictureOrderPresent && !fieldPicture)
                {
                    deltaBottom = bits.ReadSe();
                }
            }
            if (sequence.PictureOrderType == 1 && !sequence.DeltaPictureOrderAlwaysZero)
            {
                delta0 = bits.ReadSe();
                if (picture.BottomFieldPictureOrderPresent && !fieldPicture)
                {
                    delta1 = bits.ReadSe();
                }
            }
            return (lsb, deltaBottom, delta0, delta1);
        }

        private static void ValidateConfiguration(H264SequenceParameterSet sequence)
        {
            string? reason = GetUnsupportedReason(sequence);
            if (reason is not null)
            {
                throw new NotSupportedException(reason);
            }
        }

        public static string? GetUnsupportedReason(H264SequenceParameterSet sequence)
        {
            if (sequence.SeparateColourPlane && sequence.ChromaFormat != 3)
            {
                return "H.264 separate colour planes require 4:4:4 sampling.";
            }
            if (sequence.ChromaArrayType != 0 && sequence.LumaBitDepth != sequence.ChromaBitDepth)
            {
                return "H.264 luma and chroma depths must match.";
            }
            if (sequence.ChromaFormat is < 0 or > 3)
            {
                return "The H.264 chroma format is invalid.";
            }
            return sequence.LumaBitDepth is >= 8 and <= 14 ? null : "H.264 sample precision must be between 8 and 14 bits.";
        }
    }
}
