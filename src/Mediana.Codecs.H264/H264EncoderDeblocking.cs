// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264EncoderDeblocking
    {
        public static void WriteHeader(H264BitWriter bits, H264DeblockingOptions? options)
        {
            if (options is null)
            {
                bits.WriteUnsigned(1);
                return;
            }
            bits.WriteUnsigned(0);
            bits.WriteSigned(options.AlphaOffset);
            bits.WriteSigned(options.BetaOffset);
        }

        public static void Apply(H264Picture picture, H264PictureParameterSet parameters, H264Picture? reference,
            bool keyFrame, int quantizer, H264EncoderOptions encoderOptions, CancellationToken cancellationToken, bool varyingQuantizer)
        {
            if (encoderOptions.Deblocking is not H264DeblockingOptions options)
            {
                return;
            }
            H264SliceHeader header = new(picture.Sequence, parameters)
            {
                Kind = keyFrame ? H264SliceKind.I : H264SliceKind.P,
                IsIdr = keyFrame,
                Qp = quantizer,
                DeblockingIdc = 0,
                AlphaOffset = options.AlphaOffset * 2,
                BetaOffset = options.BetaOffset * 2
            };
            if (encoderOptions.EntropyCoding == H264EntropyCoding.Cabac &&
                picture.Sequence.FrameMbsOnly && picture.Sequence.ChromaArrayType is 0 or 1 && !parameters.Transform8x8)
            {
                if (varyingQuantizer)
                {
                    H264Deblocking.ApplyVariableQuantizerCabacEncoder(picture, header, cancellationToken);
                }
                else
                {
                    H264Deblocking.ApplyCabacEncoderProgressive420(picture, header, cancellationToken);
                }
                return;
            }
            H264Deblocking.ApplySingleReference(picture, header, reference?.Identity, cancellationToken);
        }
    }
}
