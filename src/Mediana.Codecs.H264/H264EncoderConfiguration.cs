// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal static class H264EncoderConfiguration
    {
        private const int Level = 41;
        private const int MaximumFrameMacroblocks = 8192;
        private const int MaximumDimensionMacroblocks = 256;
        internal const int MaximumMacroblocksPerSecond = 245760;
        internal const int MaximumBitsPerSecond = 50000000;
        internal const int MaximumCpbBits = 62500000;
        internal const int MaximumNalBitsPerSecond = MaximumBitsPerSecond / 5 * 6;
        internal const int MaximumNalCpbBits = MaximumCpbBits / 5 * 6;
        internal const int MaximumFramesPerSecond = 172;
        internal const int MinimumCompressionRatio = 2;
        internal const uint WeightedPictureId = 1;
        internal const uint BidirectionalTransformPictureId = 2;
        internal const int BidirectionalPictureOrderBits = 8;

        public static byte[] Create(VideoFormat format, MediaBufferAllocator allocator, H264EncoderOptions options,
            out int parameterSetBytes)
        {
            if (format.ScanMode != VideoScanMode.Progressive || format.PixelFormat != VideoPixelFormat.Yuv420P8 || (format.Width & 1) != 0 || (format.Height & 1) != 0)
            {
                throw new NotSupportedException("H.264 encoding requires even-sized 8-bit planar YUV 4:2:0.");
            }
            int width = checked((int)(((long)format.Width + 15) / 16));
            int height = checked((int)(((long)format.Height + 15) / 16));
            if ((long)width * height > MaximumFrameMacroblocks ||
                width > MaximumDimensionMacroblocks || height > MaximumDimensionMacroblocks)
            {
                throw new NotSupportedException("The H.264 picture exceeds level 4.1 dimensions.");
            }
            using H264BitWriter sequence = new(allocator, 4096, 0x67);
            bool adaptiveTransform = options.BidirectionalPrediction?.AdaptiveLumaTransform == true;
            (uint profile, uint constraints) = options.EntropyCoding switch
            {
                H264EntropyCoding.Cavlc => (66U, 0xC0U),
                H264EntropyCoding.Cabac when adaptiveTransform => (100U, 0U),
                H264EntropyCoding.Cabac => (77U, 0x40U),
                _ => throw new ArgumentOutOfRangeException(nameof(options))
            };
            sequence.WriteBits(profile, 8);
            sequence.WriteBits(constraints, 8);
            sequence.WriteBits(Level, 8);
            sequence.WriteUnsigned(0);
            if (adaptiveTransform)
            {
                sequence.WriteUnsigned(1);
                sequence.WriteUnsigned(0);
                sequence.WriteUnsigned(0);
                sequence.WriteFlag(false);
                sequence.WriteFlag(false);
            }
            sequence.WriteUnsigned(0);
            bool bidirectional = options.BidirectionalPrediction is not null;
            sequence.WriteUnsigned(bidirectional ? 0U : 2U);
            if (bidirectional)
            {
                sequence.WriteUnsigned(BidirectionalPictureOrderBits - 4);
            }
            uint references = bidirectional ? 2U : options.KeyFrameInterval > TimeSpan.Zero ? 1U : 0U;
            sequence.WriteUnsigned(references);
            sequence.WriteFlag(false);
            sequence.WriteUnsigned((uint)(width - 1));
            sequence.WriteUnsigned((uint)(height - 1));
            sequence.WriteFlag(true);
            sequence.WriteFlag(true);
            bool crop = width * 16 != format.Width || height * 16 != format.Height;
            sequence.WriteFlag(crop);
            if (crop)
            {
                sequence.WriteUnsigned(0);
                sequence.WriteUnsigned((uint)(width * 16 - format.Width) / 2);
                sequence.WriteUnsigned(0);
                sequence.WriteUnsigned((uint)(height * 16 - format.Height) / 2);
            }
            sequence.WriteFlag(true);
            WriteVui(sequence, format, references, options.MotionSearchRange, bidirectional ? 1U : 0U);
            using MediaBuffer sps = sequence.Finish();
            using MediaBuffer pps = WritePicture(allocator, options, 0);
            using MediaBuffer? weighted = H264LumaPredictionOffset.IsEnabled(options)
                ? WritePicture(allocator, options, WeightedPictureId) : null;
            using MediaBuffer? bidirectionalPicture = adaptiveTransform
                ? WritePicture(allocator, options, BidirectionalTransformPictureId) : null;
            parameterSetBytes = sps.Memory.Length + pps.Memory.Length + (weighted?.Memory.Length ?? 0)
                + (bidirectionalPicture?.Memory.Length ?? 0);
            int pictureSets = 1 + (weighted is null ? 0 : 1) + (bidirectionalPicture is null ? 0 : 1);
            byte[] configuration = new byte[9 + parameterSetBytes + pictureSets * 2 + (adaptiveTransform ? 4 : 0)];
            configuration[0] = 1;
            sps.Memory.Span.Slice(1, 3).CopyTo(configuration.AsSpan(1));
            configuration[4] = 0xFF;
            configuration[5] = 0xE1;
            int offset = CopyParameterSet(sps.Memory.Span, configuration, 6);
            configuration[offset++] = (byte)pictureSets;
            offset = CopyParameterSet(pps.Memory.Span, configuration, offset);
            if (weighted is not null)
            {
                offset = CopyParameterSet(weighted.Memory.Span, configuration, offset);
            }
            if (bidirectionalPicture is not null)
            {
                offset = CopyParameterSet(bidirectionalPicture.Memory.Span, configuration, offset);
                configuration[offset] = 0xFC | 1;
                configuration[offset + 1] = 0xF8;
                configuration[offset + 2] = 0xF8;
            }
            return configuration;
        }

        private static int CopyParameterSet(ReadOnlySpan<byte> parameterSet, Span<byte> configuration, int offset)
        {
            BinaryPrimitives.WriteUInt16BigEndian(configuration[offset..], (ushort)parameterSet.Length);
            parameterSet.CopyTo(configuration[(offset + 2)..]);
            return offset + 2 + parameterSet.Length;
        }

        private static MediaBuffer WritePicture(MediaBufferAllocator allocator, H264EncoderOptions options, uint id)
        {
            using H264BitWriter picture = new(allocator, 64, 0x68);
            picture.WriteUnsigned(id);
            picture.WriteUnsigned(0);
            picture.WriteFlag(options.EntropyCoding == H264EntropyCoding.Cabac);
            picture.WriteFlag(false);
            picture.WriteUnsigned(0);
            picture.WriteUnsigned(0);
            picture.WriteUnsigned(0);
            picture.WriteFlag(id == WeightedPictureId);
            picture.WriteBits(0, 2);
            picture.WriteSigned(options.Quantizer - 26);
            picture.WriteSigned(0);
            picture.WriteSigned(0);
            picture.WriteFlag(true);
            picture.WriteFlag(false);
            picture.WriteFlag(false);
            if (id == BidirectionalTransformPictureId)
            {
                picture.WriteFlag(true);
                picture.WriteFlag(false);
                picture.WriteSigned(0);
            }
            return picture.Finish();
        }

        internal static void WritePictureOrder(H264BitWriter bits, int order)
        {
            bits.WriteBits((uint)order & ((1u << BidirectionalPictureOrderBits) - 1), BidirectionalPictureOrderBits);
        }

        private static void WriteVui(H264BitWriter bits, VideoFormat format, uint references, int motionRange, uint reorder)
        {
            VideoColorInfo color = format.GetColorInterpretation();
            bits.WriteFlag(format.SampleAspectRatio is not null);
            if (format.SampleAspectRatio is SampleAspectRatio aspect)
            {
                if (aspect.Numerator > ushort.MaxValue || aspect.Denominator > ushort.MaxValue)
                {
                    throw new NotSupportedException("The H.264 sample aspect ratio exceeds its 16-bit fields.");
                }
                bits.WriteBits(255, 8);
                bits.WriteBits((uint)aspect.Numerator, 16);
                bits.WriteBits((uint)aspect.Denominator, 16);
            }
            bits.WriteFlag(false);
            bits.WriteFlag(true);
            bits.WriteBits(5, 3);
            bits.WriteFlag(color.Range switch
            {
                ColorRange.Full => true,
                ColorRange.Limited => false,
                ColorRange.Unspecified => throw new NotSupportedException("H.264 encoding requires an explicit color range."),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            });
            bits.WriteFlag(true);
            bits.WriteBits((uint)Primaries(color.Primaries), 8);
            bits.WriteBits((uint)Transfer(color.Transfer), 8);
            bits.WriteBits((uint)Matrix(color.Matrix), 8);
            bits.WriteFlag(true);
            int location = color.ChromaLocation switch
            {
                ChromaLocation.Left => 0,
                ChromaLocation.Center => 1,
                ChromaLocation.TopLeft => 2,
                ChromaLocation.Top => 3,
                ChromaLocation.BottomLeft => 4,
                ChromaLocation.Bottom => 5,
                ChromaLocation.Unspecified => throw new NotSupportedException("H.264 encoding requires an explicit chroma location."),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
            bits.WriteUnsigned((uint)location);
            bits.WriteUnsigned((uint)location);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteFlag(false);
            bits.WriteFlag(true);
            bits.WriteFlag(true);
            bits.WriteUnsigned(0);
            bits.WriteUnsigned(0);
            uint motionBits = references == 0 || motionRange == 0 ? 0U : (uint)BitOperations.Log2((uint)(motionRange * 4)) + 1;
            bits.WriteUnsigned(motionBits);
            bits.WriteUnsigned(motionBits);
            bits.WriteUnsigned(reorder);
            bits.WriteUnsigned(references);
        }

        private static int Primaries(ColorPrimaries value) => value switch
        {
            ColorPrimaries.Unspecified => 2,
            ColorPrimaries.Bt709 => 1,
            ColorPrimaries.Bt470M => 4,
            ColorPrimaries.Bt470Bg => 5,
            ColorPrimaries.Smpte170M => 6,
            ColorPrimaries.Film => 8,
            ColorPrimaries.Bt2020 => 9,
            ColorPrimaries.Xyz => 10,
            ColorPrimaries.DciP3 => 11,
            ColorPrimaries.DisplayP3 => 12,
            ColorPrimaries.Ebu3213 => 22,
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };

        private static int Transfer(TransferFunction value) => value switch
        {
            TransferFunction.Unspecified => 2,
            TransferFunction.Bt709 or TransferFunction.Bt709Oetf => 1,
            TransferFunction.Gamma22 => 4,
            TransferFunction.Gamma28 => 5,
            TransferFunction.Smpte240M => 7,
            TransferFunction.Linear => 8,
            TransferFunction.Log100 => 9,
            TransferFunction.Log316 => 10,
            TransferFunction.Iec61966_2_4 => 11,
            TransferFunction.Bt1361Extended => 12,
            TransferFunction.Srgb => 13,
            TransferFunction.Pq => 16,
            TransferFunction.Smpte428 => 17,
            TransferFunction.Hlg => 18,
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };

        private static int Matrix(MatrixCoefficients value) => value switch
        {
            MatrixCoefficients.Unspecified => 2,
            MatrixCoefficients.Rgb => 0,
            MatrixCoefficients.Bt709 => 1,
            MatrixCoefficients.Fcc => 4,
            MatrixCoefficients.Bt601 => 6,
            MatrixCoefficients.Smpte240M => 7,
            MatrixCoefficients.YCgCo => 8,
            MatrixCoefficients.Bt2020NonConstant => 9,
            MatrixCoefficients.Bt2020Constant => 10,
            MatrixCoefficients.Smpte2085 => 11,
            MatrixCoefficients.ChromaticityNonConstant => 12,
            MatrixCoefficients.ChromaticityConstant => 13,
            MatrixCoefficients.ICtCp => 14,
            MatrixCoefficients.IptC2 => 15,
            MatrixCoefficients.YCgCoRe => 16,
            MatrixCoefficients.YCgCoRo => 17,
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };
    }
}
