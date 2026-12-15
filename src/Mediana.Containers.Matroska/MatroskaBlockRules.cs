// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaBlockRules(MatroskaIndexOptions options)
    {
        private int missingBlockDurations;
        private int misplacedKeyFrameFlags;
        private int recoveredAlphaAdditionLimits;

        public void ValidateFrameCount(MatroskaTrack track, long packetCount, in MatroskaBlockHeader header)
        {
            if (header.FrameCount > options.MaximumPacketsPerTrack - packetCount)
            {
                throw new NotSupportedException("Matroska exceeds the configured per-track packet count.");
            }
            if (!track.Flags.Lacing && header.Lacing != MatroskaLacingMode.None)
            {
                throw new InvalidDataException("A Matroska block uses lacing forbidden by its track.");
            }
        }

        public ulong Validate(MatroskaTrack track, long packetCount, ulong additionLimit, in MatroskaBlockHeader header,
            in MatroskaBlockExtensions extra)
        {
            ValidateFrameCount(track, packetCount, header);
            if (!header.IsSimpleBlock && (header.Flags & 0x80) != 0)
            {
                misplacedKeyFrameFlags++;
            }
            if (!header.IsSimpleBlock && track.Timing.DefaultDurationNanoseconds is not null && extra.DurationTicks is null)
            {
                if (!options.ValidationMode.AllowsRecovery())
                {
                    throw new InvalidDataException("A Matroska BlockGroup with a track DefaultDuration requires BlockDuration.");
                }
                missingBlockDurations++;
            }
            if (extra.BlockAdditions is not null && additionLimit == 0 &&
                track.Video?.AlphaMode == 1 && options.ValidationMode.AllowsRecovery())
            {
                additionLimit = 1;
                recoveredAlphaAdditionLimits++;
            }
            return additionLimit;
        }

        public void ReportWarnings()
        {
            if (missingBlockDurations != 0)
            {
                options.WarningHandler?.Invoke($"Accepted {missingBlockDurations} Matroska BlockGroup entries without BlockDuration on tracks that declare DefaultDuration.");
            }
            if (misplacedKeyFrameFlags != 0)
            {
                options.WarningHandler?.Invoke($"Ignored a SimpleBlock key-frame flag on {misplacedKeyFrameFlags} Matroska BlockGroup blocks. BlockGroup references determine whether the packets can be used for seeking.");
            }
            if (recoveredAlphaAdditionLimits != 0)
            {
                options.WarningHandler?.Invoke($"Accepted Matroska BlockAddID 1 for alpha tracks without a positive MaxBlockAdditionID ({recoveredAlphaAdditionLimits} affected).");
            }
        }

        public static string? UnsupportedPacketSemantics(EncodedStreamInfo stream, byte flags, in MatroskaBlockExtensions? extra)
        {
            if (((flags & 8) != 0 && stream.CodecId is not ("vp8" or "vp9")) || extra?.CodecState is not null)
            {
                return "Matroska invisible frames and codec state require additional packet semantics.";
            }
            if (extra?.DiscardPaddingNanoseconds is long padding && padding != 0 &&
                !MatroskaAudioPacketSamples.SupportsPadding(stream.Format, padding))
            {
                return "The Matroska packet uses an unsupported discard padding mode.";
            }
            return null;
        }
    }
}
