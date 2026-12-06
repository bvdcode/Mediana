// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Formats.Video
{
    /// <summary>Reads checked SPS syntax and declared image properties without reconstructing pictures.</summary>
    public static class H264SequenceParser
    {
        internal const string PaddingWarning = "Ignored zero padding after H.264 SPS trailing bits.";

        public static H264SequenceParameterSet Parse(ReadOnlySpan<byte> nal, int? maxPicturePixels = null)
            => Parse(nal, maxPicturePixels, out _);

        /// <summary>Parses an SPS using the selected validation mode.</summary>
        public static H264SequenceParameterSet Parse(ReadOnlySpan<byte> nal, int? maxPicturePixels, MediaValidationMode validationMode)
            => Parse(nal, maxPicturePixels, out _, validationMode, out _);

        internal static H264SequenceParameterSet Parse(ReadOnlySpan<byte> nal, int? maxPicturePixels, out H264VuiSyntax vuiSyntax)
            => Parse(nal, maxPicturePixels, out vuiSyntax, MediaValidationMode.Compatible, out _);

        internal static H264SequenceParameterSet Parse(ReadOnlySpan<byte> nal, int? maxPicturePixels, out H264VuiSyntax vuiSyntax,
            MediaValidationMode validationMode, out bool recoveredZeroPadding)
        {
            bool allowZeroPadding = validationMode.AllowsRecovery();
            H264BitReader bits = H264Nal.Payload(nal, 7);
            int profile = (int)bits.ReadBits(8);
            int constraints = (int)bits.ReadBits(8);
            if ((constraints & 3) != 0)
            {
                throw new InvalidDataException("Reserved H.264 constraint bits are nonzero.");
            }
            int level = (int)bits.ReadBits(8);
            int id = bits.ReadUe(31, "seq_parameter_set_id");
            H264SequenceParameterSet sequence = new() { Id = id, Profile = profile, Constraints = constraints, Level = level };
            if (HasExtendedSyntax(profile))
            {
                int chromaFormat = bits.ReadUe(3, "chroma_format_idc");
                bool separateColourPlane = chromaFormat == 3 && bits.ReadFlag();
                int lumaDepth = bits.ReadUe(6, "bit_depth_luma_minus8") + 8;
                int chromaDepth = bits.ReadUe(6, "bit_depth_chroma_minus8") + 8;
                bool bypass = bits.ReadFlag();
                H264ScalingLists? scaling = bits.ReadFlag()
                    ? H264ScalingLists.Read(ref bits, chromaFormat, transform8x8: true) : null;
                sequence = sequence with
                {
                    ChromaFormat = chromaFormat,
                    SeparateColourPlane = separateColourPlane,
                    LumaBitDepth = lumaDepth,
                    ChromaBitDepth = chromaDepth,
                    TransformBypass = bypass,
                    ScalingMatrix = scaling is not null,
                    ScalingLists = scaling
                };
            }
            int frameBits = bits.ReadUe(12, "log2_max_frame_num_minus4") + 4;
            int orderType = bits.ReadUe(2, "pic_order_cnt_type");
            int orderBits = 0;
            bool deltaAlwaysZero = false;
            int nonReferenceOffset = 0;
            int topToBottomOffset = 0;
            H264PictureOrderCycle orderCycle = H264PictureOrderCycle.Empty;
            if (orderType == 0)
            {
                orderBits = bits.ReadUe(12, "log2_max_pic_order_cnt_lsb_minus4") + 4;
            }
            else if (orderType == 1)
            {
                deltaAlwaysZero = bits.ReadFlag();
                nonReferenceOffset = bits.ReadSe();
                topToBottomOffset = bits.ReadSe();
                int cycle = bits.ReadUe(255, "num_ref_frames_in_pic_order_cnt_cycle");
                Span<int> offsets = stackalloc int[cycle];
                for (int index = 0; index < cycle; index++)
                {
                    offsets[index] = bits.ReadSe();
                }
                orderCycle = new H264PictureOrderCycle(offsets);
            }
            int references = bits.ReadUe(16, "max_num_ref_frames");
            bool gapsAllowed = bits.ReadFlag();
            int widthMbs = checked(bits.ReadUe(65535, "pic_width_in_mbs_minus1") + 1);
            int heightMapUnits = checked(bits.ReadUe(65535, "pic_height_in_map_units_minus1") + 1);
            bool frameOnly = bits.ReadFlag();
            bool mbAdaptive = !frameOnly && bits.ReadFlag();
            bool direct8x8Inference = bits.ReadFlag();
            int left = 0;
            int right = 0;
            int top = 0;
            int bottom = 0;
            if (bits.ReadFlag())
            {
                left = bits.ReadUe();
                right = bits.ReadUe();
                top = bits.ReadUe();
                bottom = bits.ReadUe();
            }
            int vuiFlag = bits.BitPosition;
            int aspectEnd = -1;
            int signalStart = -1;
            int signalEnd = -1;
            int chromaEnd = -1;
            H264VuiParameters? vui = bits.ReadFlag()
                ? H264VuiParser.Parse(ref bits, references, out aspectEnd, out signalStart, out signalEnd, out chromaEnd) : null;
            vuiSyntax = new(vuiFlag, aspectEnd, signalStart, signalEnd, chromaEnd, bits.BitPosition);
            recoveredZeroPadding = bits.ReadSpsTrailingBits(allowZeroPadding);
            int chromaArray = sequence.SeparateColourPlane ? 0 : sequence.ChromaFormat;
            int cropUnitX = chromaArray switch
            {
                0 or 3 => 1,
                1 or 2 => 2,
                _ => throw new InvalidDataException("The H.264 chroma array type is invalid.")
            };
            int cropUnitY = (chromaArray == 1 ? 2 : 1) * (frameOnly ? 1 : 2);
            long codedWidth = (long)widthMbs * 16;
            long codedHeight = (long)heightMapUnits * (frameOnly ? 16 : 32);
            long width = codedWidth - ((long)left + right) * cropUnitX;
            long height = codedHeight - ((long)top + bottom) * cropUnitY;
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException("H.264 cropping removes the complete picture.");
            }
            if (maxPicturePixels is int limit && codedWidth * codedHeight > limit)
            {
                throw new NotSupportedException("The H.264 picture exceeds the configured pixel limit.");
            }
            return sequence with
            {
                FrameNumberBits = frameBits,
                PictureOrderType = orderType,
                PictureOrderBits = orderBits,
                DeltaPictureOrderAlwaysZero = deltaAlwaysZero,
                NonReferencePictureOrderOffset = nonReferenceOffset,
                TopToBottomPictureOrderOffset = topToBottomOffset,
                PictureOrderCycle = orderCycle,
                ReferenceFrames = references,
                FrameNumberGapsAllowed = gapsAllowed,
                Vui = vui,
                WidthInMbs = widthMbs,
                HeightInMapUnits = heightMapUnits,
                FrameMbsOnly = frameOnly,
                MbAdaptiveFrameField = mbAdaptive,
                Direct8x8Inference = direct8x8Inference,
                CropLeft = checked(left * cropUnitX),
                CropTop = checked(top * cropUnitY),
                Width = (int)width,
                Height = (int)height
            };
        }

        public static bool IsSupportedProfile(int profile) => profile is 66 or 77 or 88 || HasExtendedSyntax(profile);

        private static bool HasExtendedSyntax(int profile) =>
            profile is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118 or 128 or 138 or 139 or 134 or 135;

    }
}
