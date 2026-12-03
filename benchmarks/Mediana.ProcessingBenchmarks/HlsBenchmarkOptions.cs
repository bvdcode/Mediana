// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using Mediana.Codecs.H264;
using Mediana.Streaming.Hls;

namespace Mediana.ProcessingBenchmarks
{
    internal record HlsBenchmarkOptions
    {
        public int SegmentSeconds { get; init; } = 1;
        public int? AudioBitRate { get; init; }
        public int? AudioChannels { get; init; }
        public int? Quantizer { get; init; }
        public int? MotionSearchRange { get; init; }
        public bool IntegerMotionSearch { get; init; }
        public bool BidirectionalPrediction { get; init; }
        public int? BidirectionalQuantizerOffset { get; init; }
        public bool AdaptiveLumaTransform { get; init; }
        public bool TemporalQuantization { get; init; }
        public AvcHlsSegmentOptions Segments { get; init; } = new();

        public H264EncoderOptions? VideoEncoder => Quantizer is int qp ? CreateVideoOptions(qp) : null;

        private H264EncoderOptions CreateVideoOptions(int qp)
        {
            H264EncoderOptions encoder = new()
            {
                Quantizer = qp,
                EntropyCoding = H264EntropyCoding.Cabac,
                Deblocking = new(),
                IntegerMotionSearch = IntegerMotionSearch,
                BidirectionalPrediction = CreateBidirectionalOptions(),
                TemporalQuantization = TemporalQuantization
            };
            return MotionSearchRange is int range ? encoder with { MotionSearchRange = range } : encoder;
        }

        private H264BidirectionalEncodingOptions? CreateBidirectionalOptions()
        {
            if (!BidirectionalPrediction)
            {
                return null;
            }

            H264BidirectionalEncodingOptions options = new() { AdaptiveLumaTransform = AdaptiveLumaTransform };
            return BidirectionalQuantizerOffset is int offset ? options with { QuantizerOffset = offset } : options;
        }

        public static HlsBenchmarkOptions Parse(ReadOnlySpan<string> args)
        {
            HlsBenchmarkOptions options = new();
            for (int index = 0; index < args.Length; index++)
            {
                string name = args[index];
                if (name == "--temporal-quantization")
                {
                    options = options with { TemporalQuantization = true };
                    continue;
                }
                if (name == "--integer-motion-search")
                {
                    options = options with { IntegerMotionSearch = true };
                    continue;
                }
                if (name == "--b-pictures")
                {
                    options = options with { BidirectionalPrediction = true };
                    continue;
                }
                if (name == "--adaptive-b-transform")
                {
                    options = options with { AdaptiveLumaTransform = true };
                    continue;
                }
                NumberStyles style = name == "--b-qp-offset" ? NumberStyles.AllowLeadingSign : NumberStyles.None;
                if (++index == args.Length || !int.TryParse(args[index], style, CultureInfo.InvariantCulture, out int value))
                {
                    throw new ArgumentException($"Expected an integer argument after {name}.");
                }
                options = name switch
                {
                    "--segment-seconds" when value > 0 => options with { SegmentSeconds = value },
                    "--cabac-qp" when value <= 51 => options with { Quantizer = value },
                    "--b-qp-offset" when value is >= -51 and <= 51 => options with { BidirectionalQuantizerOffset = value },
                    "--motion-search-range" when value <= 64 => options with { MotionSearchRange = value },
                    "--audio-bitrate" when value > 0 => options with { AudioBitRate = value },
                    "--audio-channels" when value is 1 or 2 => options with { AudioChannels = value },
                    "--video-frame-capacity" when value > 0 => options with { Segments = options.Segments with { ParallelVideoFrameCapacity = value } },
                    "--video-groups" when value >= 2 => options with { Segments = options.Segments with { ParallelVideoGroupLimit = value } },
                    "--input-buffer-mib" when value > 0 => options with
                    {
                        Segments = options.Segments with { Input = options.Segments.Input with { BufferBudgetBytes = (long)value * 1024 * 1024 } }
                    },
                    _ => throw new ArgumentException($"Unknown or invalid HLS benchmark option {name} {value}.")
                };
            }
            if (options.TemporalQuantization && options.Quantizer is null)
            {
                throw new ArgumentException("--temporal-quantization requires --cabac-qp.");
            }
            if (options.MotionSearchRange.HasValue && options.Quantizer is null)
            {
                throw new ArgumentException("--motion-search-range requires --cabac-qp.");
            }
            if (options.IntegerMotionSearch && options.Quantizer is null)
            {
                throw new ArgumentException("--integer-motion-search requires --cabac-qp.");
            }
            if (options.BidirectionalPrediction && options.Quantizer is null)
            {
                throw new ArgumentException("--b-pictures requires --cabac-qp.");
            }
            if (options.AdaptiveLumaTransform && !options.BidirectionalPrediction)
            {
                throw new ArgumentException("--adaptive-b-transform requires --b-pictures.");
            }
            if (options.BidirectionalQuantizerOffset.HasValue && !options.BidirectionalPrediction)
            {
                throw new ArgumentException("--b-qp-offset requires --b-pictures.");
            }
            return options;
        }
    }
}
