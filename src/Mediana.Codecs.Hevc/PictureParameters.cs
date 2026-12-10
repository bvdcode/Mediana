// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Collections.Generic;
using System.IO;

namespace Mediana.Codecs.Hevc
{
    internal class PictureParameters
    {
        public int Id { get; private set; }
        public SequenceParameters Sequence { get; private set; } = null!;
        public bool DependentSlices { get; private set; }
        public bool OutputFlagPresent { get; private set; }
        public int ExtraHeaderBits { get; private set; }
        public bool SignDataHiding { get; private set; }
        public bool CabacInitPresent { get; private set; }
        public int DefaultReferences0 { get; private set; }
        public int DefaultReferences1 { get; private set; }
        public bool ConstrainedIntraPrediction { get; private set; }
        public bool WeightedPrediction { get; private set; }
        public bool WeightedBiprediction { get; private set; }
        public bool ListModificationPresent { get; private set; }
        public int Log2ParallelMergeLevel { get; private set; }
        public int InitialQp { get; private set; }
        public bool TransformSkip { get; private set; }
        public int Log2MaxTransformSkipSize { get; private set; } = 2;
        public bool CuQpDelta { get; private set; }
        public int QpDeltaDepth { get; private set; }
        public int CbQpOffset { get; private set; }
        public int CrQpOffset { get; private set; }
        public bool SliceChromaQpOffsets { get; private set; }
        public int Log2MinChromaQpOffsetSize { get; private set; }
        public (int Cb, int Cr)[] ChromaQpOffsets { get; private set; } = [];
        public bool CrossComponentPrediction { get; private set; }
        public int SaoLumaOffsetShift { get; private set; }
        public int SaoChromaOffsetShift { get; private set; }
        public bool TransquantBypass { get; private set; }
        public bool EntropyCodingSync { get; private set; }
        public HevcTileLayout Tiles { get; private set; } = null!;
        public bool LoopFilterAcrossTiles { get; private set; } = true;
        public bool LoopFilterAcrossSlices { get; private set; }
        public bool DeblockingOverride { get; private set; }
        public bool DeblockingDisabled { get; private set; }
        public int BetaOffset { get; private set; }
        public int TcOffset { get; private set; }
        public bool HeaderExtension { get; private set; }
        public ScalingLists Scaling { get; private set; } = ScalingLists.Flat;

        public static PictureParameters Read(NalPayload nal, IReadOnlyDictionary<int, SequenceParameters> sequences)
        {
            BitReader reader = HevcSyntax.Open(nal, 34);
            int id = HevcSyntax.Ue(reader, 63, "pps_pic_parameter_set_id");
            int sequenceId = HevcSyntax.Ue(reader, 15, "pps_seq_parameter_set_id");
            if (!sequences.TryGetValue(sequenceId, out SequenceParameters? sequence))
            {
                throw new InvalidDataException("PPS refers to a missing sequence parameter set.");
            }

            PictureParameters pps = new PictureParameters { Id = id, Sequence = sequence, Scaling = sequence.Scaling };
            pps.DependentSlices = reader.ReadFlag();
            pps.OutputFlagPresent = reader.ReadFlag();
            pps.ExtraHeaderBits = reader.Read(3);
            pps.SignDataHiding = reader.ReadFlag();
            pps.CabacInitPresent = reader.ReadFlag();
            pps.DefaultReferences0 = HevcSyntax.Ue(reader, 14, "num_ref_idx_l0_default_active_minus1") + 1;
            pps.DefaultReferences1 = HevcSyntax.Ue(reader, 14, "num_ref_idx_l1_default_active_minus1") + 1;
            pps.InitialQp = 26 + HevcSyntax.Se(reader, -26 - (6 * (sequence.BitDepth - 8)), 25, "init_qp_minus26");
            pps.ConstrainedIntraPrediction = reader.ReadFlag();
            pps.TransformSkip = reader.ReadFlag();
            pps.CuQpDelta = reader.ReadFlag();
            if (pps.CuQpDelta)
            {
                pps.QpDeltaDepth = HevcSyntax.Ue(reader, sequence.Log2Ctb - sequence.Log2MinCodingBlock, "diff_cu_qp_delta_depth");
            }
            pps.CbQpOffset = HevcSyntax.Se(reader, -12, 12, "pps_cb_qp_offset");
            pps.CrQpOffset = HevcSyntax.Se(reader, -12, 12, "pps_cr_qp_offset");
            pps.SliceChromaQpOffsets = reader.ReadFlag();
            pps.WeightedPrediction = reader.ReadFlag();
            pps.WeightedBiprediction = reader.ReadFlag();
            pps.TransquantBypass = reader.ReadFlag();
            bool tilesEnabled = reader.ReadFlag();
            pps.EntropyCodingSync = reader.ReadFlag();
            pps.Tiles = HevcTileLayout.Read(reader, sequence, tilesEnabled);
            if (tilesEnabled) { pps.LoopFilterAcrossTiles = reader.ReadFlag(); }
            pps.LoopFilterAcrossSlices = reader.ReadFlag();
            if (reader.ReadFlag())
            {
                pps.DeblockingOverride = reader.ReadFlag();
                pps.DeblockingDisabled = reader.ReadFlag();
                if (!pps.DeblockingDisabled)
                {
                    pps.BetaOffset = 2 * HevcSyntax.Se(reader, -6, 6, "pps_beta_offset_div2");
                    pps.TcOffset = 2 * HevcSyntax.Se(reader, -6, 6, "pps_tc_offset_div2");
                }
            }

            if (reader.ReadFlag())
            {
                pps.Scaling = ScalingLists.Read(reader);
            }
            pps.ListModificationPresent = reader.ReadFlag();
            pps.Log2ParallelMergeLevel = HevcSyntax.Ue(reader, sequence.Log2Ctb - 2, "log2_parallel_merge_level_minus2") + 2;
            pps.HeaderExtension = reader.ReadFlag();
            if (reader.ReadFlag()) { pps.ReadExtensions(reader); }
            HevcSyntax.TrailingBits(reader);
            return pps;
        }

        private void ReadExtensions(BitReader reader)
        {
            bool range = reader.ReadFlag();
            if (reader.Read(7) != 0)
            {
                throw new UnsupportedHevcFeatureException("HEVC picture extensions");
            }
            if (!range) { return; }

            if (TransformSkip)
            {
                Log2MaxTransformSkipSize = 2 + HevcSyntax.Ue(reader, Sequence.Log2MaxTransform - 2,
                    "log2_max_transform_skip_block_size_minus2");
            }
            CrossComponentPrediction = reader.ReadFlag();
            if (CrossComponentPrediction && Sequence.ChromaFormat != 3)
            {
                throw new InvalidDataException("HEVC cross-component prediction requires 4:4:4 chroma.");
            }
            if (reader.ReadFlag())
            {
                if (Sequence.ChromaFormat == 0)
                {
                    throw new InvalidDataException("Monochrome HEVC pictures cannot signal chroma QP offsets.");
                }
                int depth = HevcSyntax.Ue(reader, Sequence.Log2Ctb - Sequence.Log2MinCodingBlock, "diff_cu_chroma_qp_offset_depth");
                Log2MinChromaQpOffsetSize = Sequence.Log2Ctb - depth;
                ChromaQpOffsets = new (int Cb, int Cr)[1 + HevcSyntax.Ue(reader, 5, "chroma_qp_offset_list_len_minus1")];
                for (int i = 0; i < ChromaQpOffsets.Length; i++)
                {
                    int cb = HevcSyntax.Se(reader, -12, 12, "cb_qp_offset_list");
                    int cr = HevcSyntax.Se(reader, -12, 12, "cr_qp_offset_list");
                    ChromaQpOffsets[i] = (cb, cr);
                }
            }
            int maximumSaoShift = Math.Max(0, Sequence.BitDepth - 10);
            SaoLumaOffsetShift = HevcSyntax.Ue(reader, maximumSaoShift, "log2_sao_offset_scale_luma");
            SaoChromaOffsetShift = HevcSyntax.Ue(reader, maximumSaoShift, "log2_sao_offset_scale_chroma");
        }
    }
}
