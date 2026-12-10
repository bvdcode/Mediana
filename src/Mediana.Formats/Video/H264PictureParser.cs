// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Formats.Video
{
    internal static class H264PictureParser
    {
        internal const string PaddingWarning = "Ignored zero padding after H.264 PPS trailing bits.";

        public static (int Id, int SequenceId) ReadIdentity(ref H264BitReader bits,
            IReadOnlyDictionary<int, H264SequenceParameterSet> sequences)
        {
            int id = bits.ReadUe(255, "pic_parameter_set_id");
            int sequenceId = bits.ReadUe(31, "seq_parameter_set_id");
            if (!sequences.ContainsKey(sequenceId))
            {
                throw new InvalidDataException("The H.264 picture parameter set references a missing sequence.");
            }
            return (id, sequenceId);
        }

        public static H264PictureParameterSet Parse(ReadOnlySpan<byte> nal,
            IReadOnlyDictionary<int, H264SequenceParameterSet> sequences) => Parse(nal, sequences, MediaValidationMode.Strict, out _);

        public static H264PictureParameterSet Parse(ReadOnlySpan<byte> nal,
            IReadOnlyDictionary<int, H264SequenceParameterSet> sequences, MediaValidationMode validationMode, out bool recoveredZeroPadding)
        {
            bool allowZeroPadding = validationMode.AllowsRecovery();
            H264BitReader bits = H264Nal.Payload(nal, 8);
            (int id, int sequenceId) = ReadIdentity(ref bits, sequences);
            bool cabac = bits.ReadFlag();
            bool bottomOrder = bits.ReadFlag();
            H264SequenceParameterSet sequence = sequences[sequenceId];
            int groups = bits.ReadUe(7, "num_slice_groups_minus1") + 1;
            H264SliceGroups? sliceGroups = groups == 1 ? null : H264SliceGroups.Read(ref bits, groups, sequence);
            int referencesL0 = bits.ReadUe(31, "num_ref_idx_l0_default_active_minus1") + 1;
            int referencesL1 = bits.ReadUe(31, "num_ref_idx_l1_default_active_minus1") + 1;
            bool weighted = bits.ReadFlag();
            int biWeighted = (int)bits.ReadBits(2);
            if (biWeighted == 3)
            {
                throw new InvalidDataException("The H.264 weighted biprediction mode is invalid.");
            }
            H264Quantizer quantizer = new(sequence.LumaBitDepth);
            int initialQp = bits.ReadSe(-26 - quantizer.Offset, 25) + 26;
            int initialSwitchingQp = bits.ReadSe(-26, 25) + 26;
            int chromaOffset = bits.ReadSe(-12, 12);
            bool deblocking = bits.ReadFlag();
            bool constrained = bits.ReadFlag();
            bool redundant = bits.ReadFlag();
            bool transform8 = false;
            int secondOffset = chromaOffset;
            H264ScalingLists? scaling = null;
            if (bits.MoreRbspData(allowZeroPadding))
            {
                transform8 = bits.ReadFlag();
                if (bits.ReadFlag())
                {
                    scaling = H264ScalingLists.Read(ref bits, sequence.ChromaFormat, transform8);
                }
                secondOffset = bits.ReadSe(-12, 12);
            }
            recoveredZeroPadding = bits.ReadTrailingBits(allowZeroPadding);
            return new H264PictureParameterSet(id, sequenceId, cabac, bottomOrder, initialQp,
                chromaOffset, secondOffset, deblocking, constrained, redundant, transform8,
                referencesL0, referencesL1, weighted, biWeighted)
            {
                ScalingLists = scaling,
                SliceGroups = sliceGroups,
                InitialSwitchingQp = initialSwitchingQp
            };
        }
    }
}
