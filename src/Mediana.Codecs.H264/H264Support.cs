// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal static class H264Support
    {
        private static string? GetUnsupportedReason(H264SequenceParameterSet sequence)
        {
            string? reason = H264SliceHeaderReader.GetUnsupportedReason(sequence);
            if (reason is not null)
            {
                return reason;
            }
            if (sequence.TransformBypass)
            {
                return "H.264 transform bypass (qpprime_y_zero_transform_bypass_flag) is not supported.";
            }
            return null;
        }

        public static string? GetUnsupportedReason(H264SliceHeader header)
        {
            string? reason = GetUnsupportedReason(header.Sequence);
            if (reason is not null)
            {
                return reason;
            }
            if (header.Picture.SliceGroups is not null && (header.Picture.Cabac || !header.Sequence.AllowsArbitrarySliceOrder))
            {
                return "H.264 slice groups require CAVLC in a profile that permits flexible macroblock ordering.";
            }
            return header.Kind switch
            {
                H264SliceKind.I or H264SliceKind.P or H264SliceKind.B => null,
                H264SliceKind.Sp or H264SliceKind.Si => GetSwitchingSupportReason(header),
                _ => throw new ArgumentOutOfRangeException(nameof(header))
            };
        }

        private static string? GetSwitchingSupportReason(H264SliceHeader header)
        {
            if (header.Sequence.Profile != 88 || header.Picture.Cabac || header.Picture.Transform8x8 ||
                header.Picture.ScalingLists is not null || header.Sequence.ScalingLists is not null ||
                header.Sequence is not { ChromaFormat: 1, LumaBitDepth: 8, ChromaBitDepth: 8 })
            {
                return "H.264 SP and SI reconstruction requires Extended-profile 8-bit 4:2:0 with CAVLC and flat 4x4 scaling.";
            }
            return null;
        }

        public static string? GetUnsupportedReason(H264Configuration configuration, MediaValidationMode validationMode = MediaValidationMode.Compatible)
        {
            foreach (H264PictureParameterSet picture in configuration.Pictures.Values)
            {
                H264SequenceParameterSet sequence = configuration.Sequences[picture.SequenceId];
                string? reason = GetUnsupportedReason(sequence);
                if (reason is not null)
                {
                    return reason;
                }
                if (sequence.Profile is not (66 or 77 or 88 or 100 or 110 or 122 or 244 or 44))
                {
                    return "The H.264 profile is not supported.";
                }
                if (configuration.Extensions.TryGetValue(sequence.Id, out H264SequenceExtension? extension) &&
                    H264AuxiliaryDecoder.GetUnsupportedReason(sequence, extension) is string auxiliaryReason)
                {
                    return auxiliaryReason;
                }
                if (picture.SliceGroups is not null && (picture.Cabac || !sequence.AllowsArbitrarySliceOrder))
                {
                    return "H.264 slice groups require CAVLC in a profile that permits flexible macroblock ordering.";
                }
                if (H264PictureBufferLimits.LevelMacroblocks(sequence) is null)
                {
                    return "The H.264 level has no supported decoded picture buffer limits.";
                }
                if (sequence.FrameMbsOnly && sequence.ChromaFormat == 1 &&
                    (sequence.Vui?.ChromaLocationTop ?? 0) != (sequence.Vui?.ChromaLocationBottom ?? 0))
                {
                    return "Different top and bottom field chroma locations cannot be represented in a progressive video format.";
                }
                H264PictureBufferLimits.Read(sequence, validationMode);
                VideoScanMode scanMode = sequence.FrameMbsOnly switch
                {
                    true => VideoScanMode.Progressive,
                    false => VideoScanMode.TopField
                };
                H264VideoFormat.Create(sequence, scanMode: scanMode);
            }
            return null;
        }
    }
}
