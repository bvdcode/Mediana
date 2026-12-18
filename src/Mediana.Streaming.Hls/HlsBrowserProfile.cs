// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.H264;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats.Audio;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    internal static class HlsBrowserProfile
    {
        private const int LongEdge = 1920;
        private const int ShortEdge = 1080;
        private const int AvcLevel = 41;
        private static readonly H264StreamMetadataReader Headers = new(new() { ValidationMode = MediaValidationMode.Compatible });

        internal static bool CanCopyVideo(EncodedStreamInfo stream)
        {
            if (stream.CodecId != Headers.CodecId || Headers.Read(stream) is not VideoStreamMetadata metadata)
            {
                return false;
            }
            foreach (VideoStreamConfiguration entry in metadata.Configurations)
            {
                if (entry is not H264SequenceMetadata picture ||
                    picture.ProfileIdc is not (66 or 77 or 100) || picture.LevelIdc > AvcLevel ||
                    !picture.FrameMbsOnly || picture.LumaBitDepth != 8 || picture.ChromaBitDepth != 8 ||
                    picture.ChromaSampling != VideoChromaSampling.Sampling420 ||
                    Math.Max(picture.Width, picture.Height) > LongEdge || Math.Min(picture.Width, picture.Height) > ShortEdge)
                {
                    return false;
                }
            }
            return metadata.Configurations.Count != 0;
        }

        internal static bool CanCopyAudio(EncodedStreamInfo audio)
        {
            if (audio.CodecId != AacConfiguration.CodecId || audio.Configuration.IsEmpty) { return false; }
            AacConfiguration? config = AacConfiguration.ReadAudioSpecificConfig(audio.Configuration.Span, out _);
            return config is { ChannelCount: 1 or 2, SpectralBandReplication: not true, ParametricStereo: not true };
        }

        internal static HlsAvcEncoding Fit(HlsAvcEncoding settings, VideoDisplayMatrix matrix, FrameRate rate,
            MediaBufferAllocator allocator)
        {
            VideoPreparationOptions preparation = settings.Preparation with
            {
                OutputPixelFormat = VideoPixelFormat.Yuv420P8,
                FitEvenDimensions = true,
                InterlacedField = settings.Preparation.InterlacedField ?? VideoFieldSelection.Leading
            };
            using VideoPreparation candidate = new(settings.InputFormat, matrix, allocator, preparation with { WarningHandler = null });
            VideoFormat format = candidate.OutputFormat;
            bool portrait = format.Width < format.Height;
            H264VideoPlan plan = H264VideoPlanner.Plan(format, rate, portrait ? ShortEdge : LongEdge, portrait ? LongEdge : ShortEdge);
            if (!plan.IsSupported) { throw new NotSupportedException(plan.UnsupportedReason); }
            if (plan.Width != format.Width || plan.Height != format.Height)
            {
                preparation = preparation with { MaximumWidth = plan.Width, MaximumHeight = plan.Height };
            }
            return settings with { Preparation = preparation };
        }
    }
}
