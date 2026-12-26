// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats.Audio;
using Mediana.Processing;

namespace Mediana.Streaming.Hls
{
    internal class HlsTrackCompatibility(MediaBufferAllocator allocator, HlsVodOptions options)
    {
        internal string? Video(EncodedStreamInfo video)
        {
            if (video.DisplayMatrix is VideoDisplayMatrix matrix && matrix != VideoDisplayMatrix.Identity)
            {
                return "MPEG-TS copy cannot apply the video display transform.";
            }
            if (options.BrowserCompatible && !HlsBrowserProfile.CanCopyVideo(video))
            {
                return "The video requires conversion to the browser AVC profile.";
            }
            VideoPreparationOptions? settings = options.VideoEncoding?.Preparation ?? options.AvcPreparation?.Preparation;
            VideoFormat? format = options.VideoEncoding?.InputFormat ?? video.VideoFormat;
            if (settings?.SourceColorInterpretation is not null)
            {
                return "The requested color interpretation requires encoding.";
            }
            if (RequiresVideoPreparation(settings, format))
            {
                return "The requested video preparation requires encoding.";
            }
            return MpegTsWriter.GetUnsupportedReason(video, allocator, options.Transport);
        }

        internal string? Audio(EncodedStreamInfo audio, bool declarationsOnly)
        {
            if (options.BrowserCompatible && !HlsBrowserProfile.CanCopyAudio(audio))
            {
                return "The browser profile requires mono or stereo AAC-LC.";
            }
            if ((options.RequireAac || options.AacPreparation is { PreserveCompatibleAudio: false }) &&
                audio.CodecId != AacConfiguration.CodecId)
            {
                return "The rendition requires AAC.";
            }
            if (RequiresAudioPreparation(options.AudioEncoding))
            {
                return "The requested audio preparation requires encoding.";
            }
            if (declarationsOnly && audio.Configuration.IsEmpty &&
                audio.CodecId is AacConfiguration.CodecId or Mp2FrameHeader.CodecId or Mp3FrameHeader.CodecId)
            {
                return null;
            }
            return MpegTsWriter.GetUnsupportedReason(audio, allocator, options.Transport);
        }

        private static bool RequiresVideoPreparation(VideoPreparationOptions? settings, VideoFormat? format)
        {
            if (settings is null || format is null)
            {
                return false;
            }
            if (!settings.FitsDimensions(format, VideoDisplayMatrix.Identity))
            {
                return true;
            }
            if (settings.FitEvenDimensions && ((format.Width | format.Height) & 1) != 0)
            {
                return true;
            }
            if (settings.InterlacedField.HasValue && format.ScanMode != VideoScanMode.Progressive)
            {
                return true;
            }
            return settings.OutputPixelFormat is VideoPixelFormat pixel && pixel != format.PixelFormat;
        }

        private static bool RequiresAudioPreparation(HlsAacEncoding? settings)
        {
            if (settings is null)
            {
                return false;
            }
            if (settings.FillGapsWithSilence)
            {
                return true;
            }
            return settings.Channels is int channels && channels != settings.InputFormat.Channels.Count;
        }
    }
}
