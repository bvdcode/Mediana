// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Core.Video;
using Mediana.Processing;

namespace Mediana
{
    /// <summary>Unspecified settings allow packet copy. Explicit bit rates or quantization request encoding.</summary>
    public abstract record MediaRenditionOptions
    {
        public int? VideoStreamIndex { get; init; }
        public int? AudioStreamIndex { get; init; }
        public bool IncludeAudio { get; init; } = true;
        public int? MaximumWidth { get; init; }
        public int? MaximumHeight { get; init; }
        /// <summary>H.264 quantizer, 0–51. Lower values retain more detail.</summary>
        public int? VideoQuantizer { get; init; }
        /// <summary>Background for alpha video encoded to H.264. Defaults to black. Null requires opaque input.</summary>
        public VideoBackgroundColor? BackgroundColor { get; init; } = VideoBackgroundColor.Black;
        public int? VideoBitRate { get; init; }
        public int? AudioBitRate { get; init; }
        public int? AudioChannels { get; init; }
        public Action<string>? WarningHandler { get; init; }

        internal bool EncodeVideo => VideoQuantizer.HasValue || VideoBitRate.HasValue;
        internal bool EncodeAudio => AudioBitRate.HasValue || AudioChannels.HasValue;
        internal bool Resize => MaximumWidth.HasValue || MaximumHeight.HasValue;

        internal void Validate()
        {
            ArgumentOutOfRangeException.ThrowIfNegative(VideoStreamIndex ?? 0, nameof(VideoStreamIndex));
            ArgumentOutOfRangeException.ThrowIfNegative(AudioStreamIndex ?? 0, nameof(AudioStreamIndex));
            ArgumentOutOfRangeException.ThrowIfLessThan(MaximumWidth ?? 2, 2, nameof(MaximumWidth));
            ArgumentOutOfRangeException.ThrowIfLessThan(MaximumHeight ?? 2, 2, nameof(MaximumHeight));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(VideoBitRate ?? 1, nameof(VideoBitRate));
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(AudioBitRate ?? 1, nameof(AudioBitRate));
            if (VideoQuantizer is < 0 or > 51)
            {
                throw new ArgumentOutOfRangeException(nameof(VideoQuantizer));
            }
            if (AudioChannels is not (null or 1 or 2))
            {
                throw new ArgumentOutOfRangeException(nameof(AudioChannels));
            }
            if (!IncludeAudio && (EncodeAudio || AudioStreamIndex.HasValue))
            {
                throw new ArgumentException("Audio settings require audio output.");
            }
        }

        internal H264EncoderOptions VideoEncoder()
        {
            H264EncoderOptions options = new()
            {
                EntropyCoding = H264EntropyCoding.Cabac,
                RateControl = VideoBitRate is int rate ? new() { BitRate = rate } : null
            };
            return VideoQuantizer is int qp ? options with { Quantizer = qp } : options;
        }

        internal VideoPreparationOptions Preparation() => new()
        {
            MaximumWidth = MaximumWidth,
            MaximumHeight = MaximumHeight,
            LimitDisplayDimensions = true,
            FitEvenDimensions = true,
            OutputPixelFormat = VideoPixelFormat.Yuv420P8,
            RgbConversion = new(),
            BackgroundColor = BackgroundColor,
            WarningHandler = WarningHandler
        };

        internal AacEncoderOptions AudioEncoder()
        {
            AacEncoderOptions options = new() { ClampBitRateToMaximum = true, WarningHandler = WarningHandler };
            return AudioBitRate is int rate ? options with { BitRate = rate } : options;
        }
    }
}
