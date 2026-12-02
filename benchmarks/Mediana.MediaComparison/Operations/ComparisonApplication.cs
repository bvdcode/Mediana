// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs.H264;

namespace Mediana.OperationComparison
{
    internal static class ComparisonApplication
    {
        internal static Task RunAsync(string[] arguments)
        {
            if (arguments.Length is 4 or 5 && arguments[0] == "h264-baseline-transcode")
            {
                int bitRate = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                bool parallelSlices = arguments.Length == 5 && (arguments[4] switch
                {
                    "slices" => true,
                    _ => throw new ArgumentException("Expected slices as the optional Baseline scheduling mode.")
                });
                return H264EncodingComparison.TranscodeBaselineAsync(arguments[1], arguments[2], bitRate, parallelSlices);
            }
            if (arguments.Length is >= 5 and <= 7 && arguments[0] == "h264-fast-cabac-transcode")
            {
                bool integerMotionSearch = arguments[^1] == "--integer-motion-search";
                bool bidirectionalPrediction = arguments[^1] == "--b-pictures";
                int schedulingArguments = integerMotionSearch || bidirectionalPrediction ? arguments.Length - 1 : arguments.Length;
                (bool Buffered, int? FrameCapacity) scheduling = (arguments[4], schedulingArguments) switch
                {
                    ("serial", 5) => (false, null),
                    ("buffered", 5) => (true, null),
                    ("groups", 6) => (false, int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture)),
                    _ => throw new ArgumentException("Expected serial, buffered or groups followed by a frame capacity.")
                };
                return H264EncodingComparison.TranscodeFastCabacAsync(arguments[1], arguments[2],
                    int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture), scheduling.Buffered,
                    scheduling.FrameCapacity, integerMotionSearch, bidirectionalPrediction);
            }
            if (arguments.Length is >= 6 and <= 10 && arguments[0] == "h264-encode")
            {
                H264EntropyCoding entropy = H264EntropyCoding.Cavlc;
                if (arguments.Length >= 7)
                {
                    entropy = arguments[6] switch
                    {
                        "cavlc" => H264EntropyCoding.Cavlc,
                        "cabac" => H264EntropyCoding.Cabac,
                        _ => throw new ArgumentException("Expected cavlc or cabac entropy coding.")
                    };
                }
                H264MacroblockAnalysis analysis = H264MacroblockAnalysis.Fast;
                if (arguments.Length >= 8)
                {
                    analysis = arguments[7] switch
                    {
                        "fast" => H264MacroblockAnalysis.Fast,
                        "rd" => H264MacroblockAnalysis.RateDistortion,
                        _ => throw new ArgumentException("Expected fast or rd macroblock analysis.")
                    };
                }
                H264DeblockingOptions? deblocking = null;
                if (arguments.Length >= 9)
                {
                    deblocking = arguments[8] switch
                    {
                        "filter" => new(),
                        "unfiltered" => null,
                        _ => throw new ArgumentException("Expected filter or unfiltered reconstruction.")
                    };
                }
                MemoryPool<byte>? bufferPool = null;
                if (arguments.Length == 10)
                {
                    bufferPool = arguments[9] switch
                    {
                        "pooled" => MemoryPool<byte>.Shared,
                        "unpooled" => null,
                        _ => throw new ArgumentException("Expected pooled or unpooled media buffers.")
                    };
                }
                return H264EncodingComparison.RunAsync(arguments[1], arguments[2], int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture),
                    int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture),
                    int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture), entropy, analysis, deblocking, bufferPool);
            }
            if (arguments.Length != 3)
            {
                throw new ArgumentException("Expected operation, input and new output path.");
            }
            return arguments[0] switch
            {
                "audio" => AudioComparison.RunAsync(arguments[1], arguments[2]),
                "video" => VideoComparison.RunAsync(arguments[1], arguments[2]),
                "video-yuv" => VideoComparison.RunAsync(arguments[1], arguments[2], true, true),
                "video-pooled" => VideoComparison.RunAsync(arguments[1], arguments[2], true),
                "ogg" => PacketComparison.RunAsync(arguments[1], arguments[2]),
                "xlsx" => SpreadsheetComparison.RunAsync(arguments[1], arguments[2]),
                "webp" => AnimationComparison.DecodeWebpAsync(arguments[1], arguments[2]),
                "tgs" => AnimationComparison.RenderTgsAsync(arguments[1], arguments[2]),
                _ => throw new ArgumentException("Unknown comparison operation.")
            };
        }
    }
}
