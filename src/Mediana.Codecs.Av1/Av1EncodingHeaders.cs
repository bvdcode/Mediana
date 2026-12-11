// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Av1
{
    internal class Av1EncodingHeaders
    {
        private const int MainProfile = 0;
        private const int MaximumParametersLevel = 31;
        private const int MaximumDimension = 1 << 16;
        private const int FrameSizeLength = 4;
        private const byte SizedFrameObu = 0x32;
        private readonly byte[] keyFrame;
        private readonly byte[]? interFrame;

        internal Av1EncodingHeaders(VideoFormat format, bool monochrome, int quantizerIndex, bool inter)
        {
            if (format.Height > MaximumDimension || format.Width > MaximumDimension)
            {
                throw new NotSupportedException("The picture exceeds the AV1 sequence dimension fields.");
            }
            VideoColorInfo color = format.GetColorInterpretation();
            CicpColorDescription cicp = new(CicpColorimetry.GetPrimariesCode(color.Primaries),
                CicpColorimetry.GetTransferCode(color.Transfer), CicpColorimetry.GetMatrixCode(color.Matrix),
                color.Range switch
                {
                    ColorRange.Full => true,
                    ColorRange.Limited or ColorRange.Unspecified => false,
                    _ => throw new ArgumentOutOfRangeException(nameof(format))
                });
            if (format.ColorDescription is VideoColorDescription description)
            {
                CicpColorDescription resolved = description.ResolveCicp(cicp)
                    ?? throw new NotSupportedException("The AV1 sequence cannot represent the input color description.");
                cicp = new(resolved.Primaries, resolved.Transfer, resolved.Matrix, resolved.FullRange ?? cicp.FullRange);
            }
            if (cicp.Matrix == 0)
            {
                throw new NotSupportedException("The AV1 Main profile does not allow an identity matrix.");
            }
            int chromaPosition = color.ChromaLocation switch
            {
                ChromaLocation.Unspecified or ChromaLocation.Center => 0,
                ChromaLocation.Left when !monochrome => 1,
                ChromaLocation.TopLeft when !monochrome => 2,
                _ => throw new NotSupportedException("The AV1 sequence cannot represent this chroma sample location.")
            };
            Span<byte> sequencePayload = stackalloc byte[24];
            int bytes = WriteSequence(sequencePayload, format.Width, format.Height, monochrome, cicp, chromaPosition);
            Sequence = Av1SequenceHeader.Parse(sequencePayload[..bytes]);
            Configuration = new byte[Av1CodecConfigurationRecord.HeaderBytes + 2 + bytes];
            Configuration[0] = 0x81;
            Configuration[1] = MaximumParametersLevel;
            Configuration[2] = (byte)((monochrome ? 16 : 0) | 12 | chromaPosition);
            Configuration[4] = 0x0A;
            Configuration[5] = (byte)bytes;
            sequencePayload[..bytes].CopyTo(Configuration.AsSpan(6));

            (int renderWidth, int renderHeight) = RenderSize(format);
            Span<byte> frameHeader = stackalloc byte[16];
            bytes = WriteFrame(frameHeader, format.Width, format.Height, renderWidth, renderHeight, monochrome, quantizerIndex, true);
            keyFrame = frameHeader[..bytes].ToArray();
            if (inter)
            {
                bytes = WriteFrame(frameHeader, format.Width, format.Height, renderWidth, renderHeight, monochrome, quantizerIndex, false);
                interFrame = frameHeader[..bytes].ToArray();
            }
        }

        internal Av1SequenceHeader Sequence { get; }
        internal byte[] Configuration { get; }

        internal int StartPacket(Av1EncodedBuffer output, bool temporalDelimiter, bool keyPicture)
        {
            if (temporalDelimiter) { output.Write([0x12, 0]); }
            if (keyPicture) { output.Write(Configuration.AsSpan(Av1CodecConfigurationRecord.HeaderBytes)); }
            output.WriteByte(SizedFrameObu);
            int sizeOffset = output.Length;
            output.Reserve(FrameSizeLength);
            output.Write(keyPicture ? keyFrame : interFrame ?? throw new InvalidOperationException("AV1 inter picture headers are unavailable."));
            return sizeOffset;
        }

        internal static void FinishPacket(Av1EncodedBuffer output, int sizeOffset)
        {
            int size = output.Length - sizeOffset - FrameSizeLength;
            if (size >= 1 << (FrameSizeLength * 7))
            {
                throw new NotSupportedException("The AV1 frame exceeds the supported OBU size.");
            }
            Span<byte> encoded = output.Span.Slice(sizeOffset, FrameSizeLength);
            for (int index = 0; index < encoded.Length - 1; index++)
            {
                encoded[index] = (byte)((size & 127) | 128);
                size >>= 7;
            }
            encoded[^1] = (byte)size;
        }

        private static int WriteSequence(Span<byte> destination, int width, int height, bool monochrome,
            CicpColorDescription cicp, int chromaPosition)
        {
            Av1HeaderBits bits = new(destination);
            bits.Write(MainProfile, 3);
            bits.Flag(false); // still_picture
            bits.Flag(false); // reduced_still_picture_header
            bits.Flag(false); // timing_info_present_flag
            bits.Flag(false); // initial_display_delay_present_flag
            bits.Write(0, 5); // operating_points_cnt_minus_1
            bits.Write(0, 12); // operating_point_idc
            bits.Write(MaximumParametersLevel, 5);
            bits.Flag(false); // seq_tier

            int widthBits = BitOperations.Log2((uint)Math.Max(1, width - 1)) + 1;
            int heightBits = BitOperations.Log2((uint)Math.Max(1, height - 1)) + 1;
            bits.Write(widthBits - 1, 4);
            bits.Write(heightBits - 1, 4);
            bits.Write(width - 1, widthBits);
            bits.Write(height - 1, heightBits);
            bits.Flag(false); // frame_id_numbers_present_flag
            bits.Flag(false); // use_128x128_superblock
            bits.Flag(false); // enable_filter_intra
            bits.Flag(false); // enable_intra_edge_filter
            bits.Flag(false); // enable_interintra_compound
            bits.Flag(false); // enable_masked_compound
            bits.Flag(false); // enable_warped_motion
            bits.Flag(false); // enable_dual_filter
            bits.Flag(false); // enable_order_hint
            bits.Flag(false); // seq_choose_screen_content_tools
            bits.Flag(false); // seq_force_screen_content_tools
            bits.Flag(false); // enable_superres
            bits.Flag(false); // enable_cdef
            bits.Flag(false); // enable_restoration
            bits.Flag(false); // high_bitdepth
            bits.Flag(monochrome);
            bool hasColor = cicp.Primaries != 2 || cicp.Transfer != 2 || cicp.Matrix != 2;
            bits.Flag(hasColor);
            if (hasColor)
            {
                bits.Write(cicp.Primaries, 8);
                bits.Write(cicp.Transfer, 8);
                bits.Write(cicp.Matrix, 8);
            }
            bits.Flag(cicp.FullRange == true);
            if (!monochrome)
            {
                bits.Write(chromaPosition, 2);
                bits.Flag(false); // separate_uv_delta_q
            }
            bits.Flag(false); // film_grain_params_present
            bits.Flag(true); // trailing_one_bit
            return bits.Finish();
        }

        private static int WriteFrame(Span<byte> destination, int width, int height, int renderWidth, int renderHeight,
            bool monochrome, int quantizerIndex, bool keyPicture)
        {
            Av1HeaderBits bits = new(destination);
            bits.Flag(false); // show_existing_frame
            bits.Write((int)(keyPicture ? Av1FrameType.Key : Av1FrameType.Inter), 2);
            bits.Flag(true); // show_frame
            if (!keyPicture) { bits.Flag(true); } // error_resilient_mode
            bits.Flag(false); // disable_cdf_update
            bits.Flag(false); // frame_size_override_flag
            if (!keyPicture)
            {
                bits.Write(1, 8); // refresh_frame_flags
                bits.Write(0, Av1ReferenceIndices.Count * 3); // ref_frame_idx
            }
            bool differentRenderSize = renderWidth != width || renderHeight != height;
            bits.Flag(differentRenderSize);
            if (differentRenderSize)
            {
                bits.Write(renderWidth - 1, 16);
                bits.Write(renderHeight - 1, 16);
            }
            if (!keyPicture)
            {
                bits.Flag(false); // allow_high_precision_mv
                bits.Flag(false); // is_filter_switchable
                bits.Write(0, 2); // EIGHTTAP
                bits.Flag(false); // is_motion_mode_switchable
            }
            bits.Flag(true); // disable_frame_end_update_cdf
            bits.Flag(true); // uniform_tile_spacing_flag
            if (width > 64) { bits.Flag(false); } // increment_tile_cols_log2
            if (height > 64) { bits.Flag(false); } // increment_tile_rows_log2
            bits.Write(quantizerIndex, 8); // base_q_idx
            bits.Flag(false); // DeltaQYDc coded
            if (!monochrome)
            {
                bits.Flag(false); // DeltaQUDc coded
                bits.Flag(false); // DeltaQUAc coded
            }
            bits.Flag(false); // using_qmatrix
            bits.Flag(false); // segmentation_enabled
            if (quantizerIndex != 0)
            {
                bits.Flag(false); // delta_q_present
                bits.Write(0, 12); // loop_filter_level[0..1]
                bits.Write(0, 4); // loop_filter_sharpness and loop_filter_delta_enabled
                bits.Flag(false); // tx_mode_select
            }
            if (!keyPicture) { bits.Flag(false); } // reference_select
            bits.Flag(quantizerIndex != 0); // reduced_tx_set
            if (!keyPicture) { bits.Write(0, Av1ReferenceIndices.Count); } // is_global
            return bits.Finish();
        }

        private static (int Width, int Height) RenderSize(VideoFormat format)
        {
            if (format.SampleAspectRatio is not SampleAspectRatio aspect || aspect == SampleAspectRatio.Square)
            {
                return (format.Width, format.Height);
            }
            long width = (long)format.Width * aspect.Numerator;
            long height = (long)format.Height * aspect.Denominator;
            if (width % aspect.Denominator == 0 && width / aspect.Denominator <= MaximumDimension)
            {
                return ((int)(width / aspect.Denominator), format.Height);
            }
            long common = (long)BigInteger.GreatestCommonDivisor(width, height);
            width /= common;
            height /= common;
            if (Math.Max(width, height) > MaximumDimension)
            {
                throw new NotSupportedException("The AV1 render dimensions cannot represent the exact input aspect ratio.");
            }
            int scale = Math.Clamp((int)(format.Height / height), 1, (int)(MaximumDimension / Math.Max(width, height)));
            return ((int)(width * scale), (int)(height * scale));
        }
    }
}
