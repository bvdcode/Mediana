// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Formats.Video
{
    internal readonly record struct H264PictureBufferLimits(int ReorderFrames, int DecodedFrames, bool ExceedsDeclaredLevel = false)
    {
        private const int MaximumFrames = 16;
        private const int MaximumSupportedMacroblocks = 696320;

        public static H264PictureBufferLimits Read(H264SequenceParameterSet sequence, MediaValidationMode validationMode = MediaValidationMode.Compatible)
        {
            int maximumMbs = LevelMacroblocks(sequence)
                ?? throw new NotSupportedException("The H.264 level has no supported decoded picture buffer limits.");
            long pictureMbs = PictureMacroblocks(sequence);
            if (pictureMbs <= 0 || pictureMbs > MaximumSupportedMacroblocks)
            {
                throw new InvalidDataException("The H.264 picture exceeds the supported decoded picture buffer.");
            }
            int maximumFrames = Math.Min(maximumMbs / (int)pictureMbs, MaximumFrames);
            bool exceedsDeclaredLevel = RequiredFrames(sequence) > maximumFrames;
            if (exceedsDeclaredLevel)
            {
                if (validationMode == MediaValidationMode.Strict)
                {
                    throw new InvalidDataException("The H.264 picture or its decoded picture buffer exceeds the declared level.");
                }
                maximumFrames = Math.Min(MaximumSupportedMacroblocks / (int)pictureMbs, MaximumFrames);
            }
            bool intraOnly = sequence.Profile is 44 or 86 or 100 or 110 or 122 or 244 && (sequence.Constraints & 16) != 0;
            int inferredFrames = intraOnly ? 0 : maximumFrames;
            int buffering = sequence.Vui?.MaxDecodedFrameBuffering ?? inferredFrames;
            int reorder = sequence.Vui?.MaxReorderFrames ?? inferredFrames;
            if (buffering < sequence.ReferenceFrames || buffering > maximumFrames || reorder < 0 || reorder > buffering)
            {
                throw new InvalidDataException("The H.264 reference and output buffering requirements exceed the supported decoded picture buffer.");
            }
            // Rec. ITU-T H.264, 8.2.1.3: type-two output order equals decoding order.
            return new H264PictureBufferLimits(sequence.PictureOrderType == 2 ? 0 : reorder, Math.Max(1, buffering), exceedsDeclaredLevel);
        }

        public static bool UnderstatesBuffer(H264SequenceParameterSet sequence) =>
            LevelMacroblocks(sequence) is int maximumMbs &&
            PictureMacroblocks(sequence) > maximumMbs / RequiredFrames(sequence);

        private static long PictureMacroblocks(H264SequenceParameterSet sequence) =>
            (long)sequence.WidthInMbs * sequence.HeightInMapUnits * (sequence.FrameMbsOnly ? 1 : 2);

        private static int RequiredFrames(H264SequenceParameterSet sequence) =>
            Math.Max(1, sequence.Vui?.MaxDecodedFrameBuffering ?? sequence.ReferenceFrames);

        // Rec. ITU-T H.264, Table A-1, MaxDpbMbs.
        public static int? LevelMacroblocks(H264SequenceParameterSet sequence) => sequence.Level switch
        {
            9 or 10 => 396,
            11 when sequence.Profile is 66 or 77 or 88 && (sequence.Constraints & 16) != 0 => 396,
            11 => 900,
            12 or 13 or 20 => 2376,
            21 => 4752,
            22 or 30 => 8100,
            31 => 18000,
            32 => 20480,
            40 or 41 => 32768,
            42 => 34816,
            50 => 110400,
            51 or 52 => 184320,
            60 or 61 or 62 => MaximumSupportedMacroblocks,
            _ => null
        };
    }
}
