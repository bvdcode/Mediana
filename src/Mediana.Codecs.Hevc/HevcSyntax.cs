// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO;
using Mediana.Core;

namespace Mediana.Codecs.Hevc
{
    internal static class HevcSyntax
    {
        public const int ParameterExtensionFlagCount = 8;

        public static int Ue(BitReader reader, int maximum, string field)
        {
            uint value = reader.ReadUev();
            if (value > (uint)maximum)
            {
                throw new InvalidDataException("HEVC field is out of range: " + field + ".");
            }
            return (int)value;
        }

        public static int Se(BitReader reader, int minimum, int maximum, string field)
        {
            int value = reader.ReadSev();
            if ((value < minimum) || (value > maximum))
            {
                throw new InvalidDataException("HEVC field is out of range: " + field + ".");
            }
            return value;
        }

        public static BitReader Open(NalPayload nal, int type)
        {
            if (nal.Type != type)
            {
                throw new InvalidDataException("Unexpected HEVC parameter set type.");
            }
            BitReader reader = new BitReader(nal.Bytes);
            reader.SkipBits(16);
            return reader;
        }

        public static void Alignment(BitReader reader)
        {
            if (!reader.ReadFlag())
            {
                throw new InvalidDataException("Missing HEVC alignment stop bit.");
            }
            while (!reader.ByteAligned())
            {
                if (reader.ReadFlag())
                {
                    throw new InvalidDataException("Nonzero HEVC alignment padding.");
                }
            }
        }

        public static void TrailingBits(BitReader reader)
        {
            Alignment(reader);
            if (reader.BitsRemaining != 0)
            {
                throw new InvalidDataException("Unexpected data after HEVC parameter set.");
            }
        }

        public static bool IsSupportedProfile(int profile, MediaValidationMode validationMode) =>
            profile is >= 1 and <= 5 || (profile == 0 && validationMode == MediaValidationMode.Compatible);

        public static int ProfileTierLevel(BitReader reader, int maxSubLayer, MediaValidationMode validationMode, out int level)
        {
            int profileSpace = reader.Read(2);
            if (profileSpace != 0)
            {
                throw new UnsupportedHevcFeatureException("HEVC profile space " + profileSpace);
            }
            reader.SkipBits(1);
            int profile = reader.Read(5);
            reader.SkipBits(32 + 48);
            level = reader.Read(8);
            if (!IsSupportedProfile(profile, validationMode))
            {
                throw new UnsupportedHevcFeatureException("HEVC profile " + profile);
            }
            int[] flags = new int[maxSubLayer];
            for (int i = 0; i < flags.Length; i++)
            {
                flags[i] = reader.Read(2);
            }
            if (maxSubLayer > 0)
            {
                reader.SkipBits((8 - maxSubLayer) * 2);
            }
            foreach (int flag in flags)
            {
                if ((flag & 2) != 0)
                {
                    reader.SkipBits(88);
                }
                if ((flag & 1) != 0)
                {
                    reader.SkipBits(8);
                }
            }

            return profile;
        }

        public static void ReportCompatibilityNotices(HevcCompatibilityNotice notices, Action<string> report)
        {
            if ((notices & HevcCompatibilityNotice.UnspecifiedProfile) != 0)
            {
                report("The HEVC profile is unspecified (profile 0). Decoding uses the signalled single-layer syntax.");
            }
            if ((notices & HevcCompatibilityNotice.PcmMinimum) != 0)
            {
                report("The HEVC minimum PCM block size is below the minimum coding block size. PCM applies only to existing coding blocks.");
            }
            if ((notices & HevcCompatibilityNotice.TransformSkipMaximum) != 0)
            {
                report("The HEVC transform skip limit exceeds the sequence transform block size. Using the sequence limit.");
            }
            if ((notices & HevcCompatibilityNotice.VersionOneParameterExtensions) != 0)
            {
                report("Ignoring reserved HEVC version 1 parameter-set extension data.");
            }
            if ((notices & HevcCompatibilityNotice.AdditionalCodedLayers) != 0)
            {
                report("The HEVC stream contains additional coded layers. Video output uses the base layer.");
            }
        }

        public static HevcSequenceRangeExtension ReadSequenceExtensions(BitReader reader, bool allowVersionOne,
            out bool versionOne)
        {
            versionOne = false;
            if (!reader.ReadFlag())
            {
                return default;
            }
            if (allowVersionOne && reader.RbspDataBitsRemaining < ParameterExtensionFlagCount)
            {
                SkipExtensionData(reader);
                versionOne = true;
                return default;
            }

            bool range = reader.ReadFlag();
            bool multilayer = reader.ReadFlag();
            if (reader.Read(2) != 0)
            {
                throw new UnsupportedHevcFeatureException("HEVC sequence extensions");
            }
            bool extensionData = reader.Read(4) != 0;
            HevcSequenceRangeExtension result = range ? ReadSequenceRangeExtension(reader) : default;
            if (multilayer) { reader.SkipBits(1); } // inter_view_mv_vert_constraint_flag
            if (extensionData) { SkipExtensionData(reader); }
            return result;
        }

        private static HevcSequenceRangeExtension ReadSequenceRangeExtension(BitReader reader)
        {
            bool rotation = reader.ReadFlag();
            bool transformSkipContexts = reader.ReadFlag();
            bool implicitRdpcm = reader.ReadFlag();
            bool explicitRdpcm = reader.ReadFlag();
            bool extendedPrecision = reader.ReadFlag();
            bool intraSmoothingDisabled = reader.ReadFlag();
            bool highPrecisionOffsets = reader.ReadFlag();
            bool persistentRice = reader.ReadFlag();
            bool bypassAlignment = reader.ReadFlag();
            return new(rotation, transformSkipContexts, implicitRdpcm, explicitRdpcm, extendedPrecision, intraSmoothingDisabled,
                highPrecisionOffsets, persistentRice, bypassAlignment);
        }

        public static void SkipExtensionData(BitReader reader)
        {
            ulong endPosition = reader.GetBitPosition() + (ulong)reader.BitsRemaining;
            if (reader.BitsRemaining > 8) { reader.SkipBits(reader.BitsRemaining - 8); }
            while (reader.HasMoreRbspData(endPosition))
            {
                reader.SkipBits(1);
            }
        }
    }
}
