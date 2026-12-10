// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;
using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Codecs.Hevc
{
    /// <summary>
    /// Owns one immutable parsed SPS and its scaling and colour parameters.
    /// </summary>
    /// <remarks>
    /// Width/Height are coded luma dimensions without CTB padding. CropLeft/CropTop are
    /// luma sample offsets; VisibleWidth/VisibleHeight exclude the conformance window.
    /// Luma and chroma retain their individually signalled precision.
    /// </remarks>
    internal class SequenceParameters
    {
        public int Id { get; private set; }
        public int Profile { get; private set; }
        public HevcCompatibilityNotice CompatibilityNotices { get; private set; }
        public int Level { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int CropLeft { get; private set; }
        public int CropTop { get; private set; }
        public int VisibleWidth { get; private set; }
        public int VisibleHeight { get; private set; }
        public int LumaBitDepth { get; private set; }
        public int ChromaBitDepth { get; private set; }
        public VideoPixelFormat? PixelFormat { get; private set; }
        public int ChromaFormat { get; private set; }
        public int SubWidthC => ChromaFormat switch
        {
            0 => 1,
            1 => 2,
            2 => 2,
            3 => 1,
            _ => throw new InvalidOperationException("Invalid chroma format.")
        };
        public int SubHeightC => ChromaFormat switch
        {
            0 => 1,
            1 => 2,
            2 => 1,
            3 => 1,
            _ => throw new InvalidOperationException("Invalid chroma format.")
        };
        public int Log2MinCodingBlock { get; private set; }
        public int Log2Ctb { get; private set; }
        public int Log2MinTransform { get; private set; }
        public int Log2MaxTransform { get; private set; }
        public int MaxTransformDepthInter { get; private set; }
        public bool AsymmetricMotionPartitions { get; private set; }
        public int MaxTransformDepthIntra { get; private set; }
        public int MaximumDecodedPictures { get; private set; }
        public int MaximumReorderPictures { get; private set; }
        public bool SaoEnabled { get; private set; }
        public HevcPcmParameters? Pcm { get; private set; }
        public ReferencePictureSyntax ReferencePictures { get; private set; } = null!;
        public bool TemporalMvpEnabled { get; private set; }
        public bool StrongIntraSmoothing { get; private set; }
        public HevcSequenceRangeExtension RangeExtension { get; private set; }
        internal bool AllowsVersionOneExtensions(MediaValidationMode validationMode) =>
            validationMode == MediaValidationMode.Compatible && ChromaFormat == 1 &&
            (Profile == 2 && LumaBitDepth == ChromaBitDepth && LumaBitDepth <= 10 ||
             Profile is 1 or 3 && LumaBitDepth == 8 && ChromaBitDepth == 8);

        private HevcTransformPrecision LumaPrecision { get; set; }
        private HevcTransformPrecision ChromaPrecision { get; set; }
        public HevcTransformPrecision TransformPrecision(int component) => component == 0 ? LumaPrecision : ChromaPrecision;
        public ScalingLists Scaling { get; private set; } = ScalingLists.Flat;
        public VideoInformation Video { get; private set; } = new VideoInformation();

        public static SequenceParameters Read(NalPayload nal, int maximumPixels, MediaValidationMode validationMode = MediaValidationMode.Strict)
        {
            BitReader reader = HevcSyntax.Open(nal, 33);
            reader.Read(4);
            int subLayers = reader.Read(3);
            if (subLayers > 6)
            {
                throw new InvalidDataException("Invalid HEVC sub-layer count.");
            }
            reader.ReadFlag();
            int profile = HevcSyntax.ProfileTierLevel(reader, subLayers, validationMode, out int level);
            SequenceParameters sps = new SequenceParameters { Profile = profile, Level = level };
            if (profile == 0) { sps.CompatibilityNotices = HevcCompatibilityNotice.UnspecifiedProfile; }
            sps.Id = HevcSyntax.Ue(reader, 15, "sps_seq_parameter_set_id");
            sps.ChromaFormat = HevcSyntax.Ue(reader, 3, "chroma_format_idc");
            if ((sps.ChromaFormat == 3) && reader.ReadFlag())
            {
                throw new UnsupportedHevcFeatureException("separate HEVC colour planes");
            }
            sps.ReadDimensions(reader, maximumPixels);
            sps.LumaBitDepth = HevcSyntax.Ue(reader, 8, "bit_depth_luma_minus8") + 8;
            sps.ChromaBitDepth = HevcSyntax.Ue(reader, 8, "bit_depth_chroma_minus8") + 8;

            int log2Poc = HevcSyntax.Ue(reader, 12, "log2_max_pic_order_cnt_lsb_minus4") + 4;
            bool allOrdering = reader.ReadFlag();
            for (int i = allOrdering ? 0 : subLayers; i <= subLayers; i++)
            {
                int buffering = HevcSyntax.Ue(reader, 15, "sps_max_dec_pic_buffering_minus1");
                int reorder = HevcSyntax.Ue(reader, buffering, "sps_max_num_reorder_pics");
                sps.MaximumDecodedPictures = buffering + 1;
                sps.MaximumReorderPictures = reorder;
                reader.ReadUev();
            }

            sps.ReadBlockSizes(reader);
            if (reader.ReadFlag())
            {
                sps.Scaling = reader.ReadFlag() ? ScalingLists.Read(reader) : ScalingLists.Default;
            }
            sps.AsymmetricMotionPartitions = reader.ReadFlag();
            sps.SaoEnabled = reader.ReadFlag();
            if (reader.ReadFlag())
            {
                sps.Pcm = HevcPcmParameters.Read(reader, sps, validationMode, out bool pcmMinimumBelowCodingBlock);
                if (pcmMinimumBelowCodingBlock) { sps.CompatibilityNotices |= HevcCompatibilityNotice.PcmMinimum; }
            }
            sps.ReferencePictures = ReferencePictureSyntax.Read(reader, log2Poc);
            sps.TemporalMvpEnabled = reader.ReadFlag();
            sps.StrongIntraSmoothing = reader.ReadFlag();
            if (reader.ReadFlag())
            {
                sps.Video = VideoInformation.Read(reader, subLayers);
            }
            sps.RangeExtension = HevcSyntax.ReadSequenceExtensions(reader, sps.AllowsVersionOneExtensions(validationMode),
                out bool versionOneExtensions);
            if (versionOneExtensions)
            {
                sps.CompatibilityNotices |= HevcCompatibilityNotice.VersionOneParameterExtensions;
            }
            sps.LumaPrecision = new(sps.LumaBitDepth, sps.RangeExtension.ExtendedPrecision);
            sps.ChromaPrecision = new(sps.ChromaBitDepth, sps.RangeExtension.ExtendedPrecision);
            HevcSyntax.TrailingBits(reader);
            sps.PixelFormat = HevcVideoFormat.ResolvePixelFormat(sps);
            return sps;
        }

        private void ReadDimensions(BitReader reader, int maximumPixels)
        {
            Width = HevcSyntax.Ue(reader, maximumPixels, "pic_width_in_luma_samples");
            Height = HevcSyntax.Ue(reader, maximumPixels, "pic_height_in_luma_samples");
            if ((Width == 0) || (Height == 0) || (((long)Width * Height) > maximumPixels))
            {
                throw new InvalidDataException("HEVC coded dimensions exceed the pixel limit.");
            }

            int right = 0;
            int bottom = 0;
            if (reader.ReadFlag())
            {
                CropLeft = HevcSyntax.Ue(reader, Width / SubWidthC, "conf_win_left_offset") * SubWidthC;
                right = HevcSyntax.Ue(reader, Width / SubWidthC, "conf_win_right_offset") * SubWidthC;
                CropTop = HevcSyntax.Ue(reader, Height / SubHeightC, "conf_win_top_offset") * SubHeightC;
                bottom = HevcSyntax.Ue(reader, Height / SubHeightC, "conf_win_bottom_offset") * SubHeightC;
            }

            VisibleWidth = Width - CropLeft - right;
            VisibleHeight = Height - CropTop - bottom;
            if ((VisibleWidth <= 0) || (VisibleHeight <= 0))
            {
                throw new InvalidDataException("Invalid HEVC conformance window.");
            }
        }

        private void ReadBlockSizes(BitReader reader)
        {
            Log2MinCodingBlock = HevcSyntax.Ue(reader, 3, "log2_min_luma_coding_block_size_minus3") + 3;
            Log2Ctb = Log2MinCodingBlock + HevcSyntax.Ue(reader, 6 - Log2MinCodingBlock, "log2_diff_max_min_luma_coding_block_size");
            Log2MinTransform = HevcSyntax.Ue(reader, 3, "log2_min_luma_transform_block_size_minus2") + 2;
            if ((Log2MinTransform >= Log2MinCodingBlock) || (Log2Ctb < 4))
            {
                throw new InvalidDataException("Invalid HEVC coding or transform block size.");
            }

            int maxTransform = System.Math.Min(Log2Ctb, 5);
            Log2MaxTransform = Log2MinTransform + HevcSyntax.Ue(reader, maxTransform - Log2MinTransform, "log2_diff_max_min_luma_transform_block_size");
            MaxTransformDepthInter = HevcSyntax.Ue(reader, Log2Ctb - Log2MinTransform, "max_transform_hierarchy_depth_inter");
            MaxTransformDepthIntra = HevcSyntax.Ue(reader, Log2Ctb - Log2MinTransform, "max_transform_hierarchy_depth_intra");
            int minimum = 1 << Log2MinCodingBlock;
            if (((Width % minimum) != 0) || ((Height % minimum) != 0))
            {
                throw new InvalidDataException("Coded dimensions must be multiples of the minimum coding block.");
            }
        }
    }
}
