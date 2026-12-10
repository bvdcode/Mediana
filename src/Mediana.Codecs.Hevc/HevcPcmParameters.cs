// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.IO;
using Mediana.Core;

namespace Mediana.Codecs.Hevc
{
    internal readonly record struct HevcPcmParameters(int LumaDepth, int ChromaDepth,
        int MinimumLog2Size, int MaximumLog2Size, bool LoopFilterDisabled)
    {
        public bool Includes(int log2Size) => log2Size >= MinimumLog2Size && log2Size <= MaximumLog2Size;

        public static HevcPcmParameters Read(BitReader reader, SequenceParameters sequence, MediaValidationMode validationMode,
            out bool minimumBelowCodingBlock)
        {
            int lumaDepth = reader.Read(4) + 1;
            int chromaDepth = reader.Read(4) + 1;
            if (lumaDepth > sequence.LumaBitDepth || (sequence.ChromaFormat != 0 && chromaDepth > sequence.ChromaBitDepth))
            {
                throw new InvalidDataException("HEVC PCM sample depth exceeds the picture sample depth.");
            }

            int limit = Math.Min(sequence.Log2Ctb, 5);
            int minimum = HevcSyntax.Ue(reader, limit - 3, "log2_min_pcm_luma_coding_block_size_minus3") + 3;
            minimumBelowCodingBlock = minimum < Math.Min(sequence.Log2MinCodingBlock, 5);
            if (minimumBelowCodingBlock && validationMode != MediaValidationMode.Compatible)
            {
                throw new InvalidDataException("HEVC PCM block size is below the minimum coding block size.");
            }

            int maximum = minimum + HevcSyntax.Ue(reader, limit - minimum, "log2_diff_max_min_pcm_luma_coding_block_size");
            return new HevcPcmParameters(lumaDepth, chromaDepth, minimum, maximum, reader.ReadFlag());
        }
    }
}
