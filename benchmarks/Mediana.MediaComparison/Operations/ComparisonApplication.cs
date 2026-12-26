// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using Mediana.Codecs.Alac;
using Mediana.Codecs.Av1;
using Mediana.Codecs.Ffv1;
using Mediana.Codecs.Flac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Mp3;
using Mediana.Codecs.ProRes;
using Mediana.Codecs.Vp8;
using Mediana.Containers.Av1;
using Mediana.Containers.Flac;
using Mediana.Containers.Ivf;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.Mp3;
using Mediana.Containers.Ogg;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Metadata;

namespace Mediana.OperationComparison
{
    internal static class ComparisonApplication
    {
        internal static Task RunAsync(string[] arguments)
        {
            if (arguments.Length is 8 or 9 && arguments[0] == "mjpeg-encode")
            {
                int width = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                int height = int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture);
                int framesPerSecond = int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture);
                int quality = int.Parse(arguments[6], System.Globalization.CultureInfo.InvariantCulture);
                VideoChromaSampling sampling = arguments[7] switch
                {
                    "gray" => VideoChromaSampling.Monochrome,
                    "420" => VideoChromaSampling.Sampling420,
                    "422" => VideoChromaSampling.Sampling422,
                    "444" => VideoChromaSampling.Sampling444,
                    _ => throw new ArgumentException("Expected gray, 420, 422 or 444 for Motion JPEG.")
                };
                bool optimizeHuffman = arguments.Length == 9;
                if (optimizeHuffman && arguments[8] != "--optimize-huffman")
                {
                    throw new ArgumentException("Expected --optimize-huffman as the final Motion JPEG option.");
                }
                return MjpegEncodingComparison.RunAsync(arguments[1], arguments[2], width, height, framesPerSecond, quality, sampling, optimizeHuffman);
            }
            if (arguments.Length == 4 && arguments[0] is "flac-encode" or "flac-lpc-encode" or "flac-ogg-encode")
            {
                int precision = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                FlacEncoderFactory encoder = new(precision) { EnableLinearPrediction = arguments[0] == "flac-lpc-encode" };
                return arguments[0] == "flac-ogg-encode"
                    ? AudioEncodingComparison.RunAsync(arguments[1], arguments[2], encoder, new OggWriterFactory(1))
                    : AudioEncodingComparison.RunAsync(arguments[1], arguments[2], encoder, new FlacWriterFactory());
            }
            if (arguments.Length == 4 && arguments[0] == "av1-lossless-encode")
            {
                int frames = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                return Yuv4MpegEncodingComparison.RunAsync(arguments[1], arguments[2], frames, new Av1LosslessEncoderFactory());
            }
            if (arguments.Length is 5 or 6 && arguments[0] == "av1-encode")
            {
                int frames = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                int quantizer = int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture);
                int interval = arguments.Length == 6 ? int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture) : 1;
                return Yuv4MpegEncodingComparison.RunAsync(arguments[1], arguments[2], frames,
                    new Av1EncoderFactory(quantizer, interval), new Mp4WriterFactory());
            }
            if (arguments.Length is 5 or 6 && arguments[0] == "vp8-encode")
            {
                int frames = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                int quantizer = int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture);
                int interval = arguments.Length == 6 ? int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture) : 30;
                return Yuv4MpegEncodingComparison.RunAsync(arguments[1], arguments[2], frames,
                    new Vp8EncoderFactory(quantizer, interval), new WebmWriterFactory());
            }
            if (arguments.Length == 5 && arguments[0] == "prores-encode")
            {
                int frames = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                int quantizer = int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture);
                return Yuv4MpegEncodingComparison.RunAsync(arguments[1], arguments[2], frames,
                    new ProResEncoderFactory(quantizer), new MovWriterFactory());
            }
            if (arguments.Length == 4 && arguments[0] == "ffv1-encode")
            {
                int frames = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                return Yuv4MpegEncodingComparison.RunAsync(arguments[1], arguments[2], frames,
                    new Ffv1EncoderFactory(), new MatroskaWriterFactory());
            }
            if (arguments.Length == 4 && arguments[0] == "mp3-encode")
            {
                int bitRate = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                return AudioEncodingComparison.RunAsync(arguments[1], arguments[2],
                    new Mp3EncoderFactory(new() { BitRate = bitRate }), new Mp3WriterFactory());
            }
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
            if (arguments.Length >= 5 && arguments[0] == "h264-fast-cabac-transcode")
            {
                (bool Buffered, int? FrameCapacity, int FirstOption) scheduling = arguments[4] switch
                {
                    "serial" => (false, null, 5),
                    "buffered" => (true, null, 5),
                    "groups" when arguments.Length >= 6 =>
                        (false, int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture), 6),
                    _ => throw new ArgumentException("Expected serial, buffered or groups followed by a frame capacity.")
                };
                bool integerMotionSearch = false;
                bool bidirectionalPrediction = false;
                bool adaptiveTransform = false;
                int? bidirectionalQuantizerOffset = null;
                for (int index = scheduling.FirstOption; index < arguments.Length; index++)
                {
                    switch (arguments[index])
                    {
                        case "--integer-motion-search" when !integerMotionSearch:
                            integerMotionSearch = true;
                            break;
                        case "--b-pictures" when !bidirectionalPrediction:
                            bidirectionalPrediction = true;
                            break;
                        case "--adaptive-b-transform" when !adaptiveTransform:
                            adaptiveTransform = true;
                            break;
                        case "--b-qp-offset" when bidirectionalQuantizerOffset is null && index + 1 < arguments.Length:
                            bidirectionalQuantizerOffset = int.Parse(arguments[++index], System.Globalization.CultureInfo.InvariantCulture);
                            ArgumentOutOfRangeException.ThrowIfLessThan(bidirectionalQuantizerOffset.Value, -51);
                            ArgumentOutOfRangeException.ThrowIfGreaterThan(bidirectionalQuantizerOffset.Value, 51);
                            break;
                        default:
                            throw new ArgumentException($"Unexpected Fast CABAC option '{arguments[index]}'.");
                    }
                }
                if (adaptiveTransform && !bidirectionalPrediction)
                {
                    throw new ArgumentException("--adaptive-b-transform requires --b-pictures.");
                }
                H264BidirectionalEncodingOptions? reordering = bidirectionalPrediction
                    ? new() { AdaptiveLumaTransform = adaptiveTransform } : null;
                if (bidirectionalQuantizerOffset is int offset)
                {
                    if (reordering is null)
                    {
                        throw new ArgumentException("--b-qp-offset requires --b-pictures.");
                    }
                    reordering = reordering with { QuantizerOffset = offset };
                }
                return H264EncodingComparison.TranscodeFastCabacAsync(arguments[1], arguments[2],
                    int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture), scheduling.Buffered,
                    scheduling.FrameCapacity, integerMotionSearch, reordering);
            }
            if (arguments.Length is >= 6 and <= 11 && arguments[0] == "h264-encode")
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
                if (arguments.Length >= 10)
                {
                    bufferPool = arguments[9] switch
                    {
                        "pooled" => MemoryPool<byte>.Shared,
                        "unpooled" => null,
                        _ => throw new ArgumentException("Expected pooled or unpooled media buffers.")
                    };
                }
                H264BidirectionalEncodingOptions? bidirectionalPrediction = null;
                if (arguments.Length == 11)
                {
                    bidirectionalPrediction = arguments[10] switch
                    {
                        "ip" => null,
                        "adaptive-b" => new() { AdaptiveLumaTransform = true },
                        _ => throw new ArgumentException("Expected ip or adaptive-b picture analysis.")
                    };
                }
                return H264EncodingComparison.RunAsync(arguments[1], arguments[2], int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture),
                    int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture),
                    int.Parse(arguments[5], System.Globalization.CultureInfo.InvariantCulture), entropy, analysis, deblocking, bufferPool,
                    bidirectionalPrediction);
            }
            if (arguments.Length >= 2 && arguments[0] == "video-decode-count")
            {
                return arguments.Length switch
                {
                    2 => VideoComparison.RunAsync(arguments[1], null, pooled: true),
                    3 or 4 => VideoComparison.RunAsync(arguments[1], arguments.Length == 4 ? arguments[3] : null,
                        frameLimit: int.Parse(arguments[2], System.Globalization.CultureInfo.InvariantCulture)),
                    _ => throw new ArgumentException("Use video-decode-count input [frames [hash-output]].")
                };
            }
            if (arguments.Length == 4 && arguments[0] is "video-corpus-av1-tiles-md5" or "video-corpus-av1-tiles-yuv1d")
            {
                return Av1TileListComparison.RunAsync(arguments[1], arguments[2],
                    int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture),
                    digest: arguments[0] == "video-corpus-av1-tiles-md5");
            }
            if (arguments.Length == 3 && arguments[0] == "video-corpus-count")
            {
                int streamIndex = int.Parse(arguments[2], System.Globalization.CultureInfo.InvariantCulture);
                ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
                return VideoComparison.RunAsync(arguments[1], null, pooled: true, streamIndex: streamIndex,
                    budget: long.MaxValue, engine: VideoCorpusEngine.Create(), allowUnknownDuration: true,
                    allowUnknownPresentationTime: true);
            }
            if (arguments.Length is 4 or 6 && arguments[0] is "video-corpus" or "video-corpus-yuv" or "video-corpus-yuv-words" or "video-corpus-yuv-md5")
            {
                int streamIndex = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
                Av1DecoderOptions? av1 = null;
                if (arguments.Length == 6)
                {
                    av1 = new()
                    {
                        OperatingPointIndex = int.Parse(arguments[4], System.Globalization.CultureInfo.InvariantCulture),
                        OutputAllSpatialLayers = bool.Parse(arguments[5])
                    };
                }
                VideoComparisonOutput output = arguments[0] switch
                {
                    "video-corpus" => VideoComparisonOutput.FrameHashes,
                    "video-corpus-yuv" => VideoComparisonOutput.NativePixels,
                    "video-corpus-yuv-words" => VideoComparisonOutput.PlanarWords,
                    "video-corpus-yuv-md5" => VideoComparisonOutput.NativePixelsMd5,
                    _ => throw new ArgumentOutOfRangeException(nameof(arguments))
                };
                return VideoComparison.RunAsync(arguments[1], arguments[2], pooled: true, streamIndex: streamIndex,
                    budget: long.MaxValue, engine: VideoCorpusEngine.Create(av1), allowUnknownDuration: true,
                    allowUnknownPresentationTime: true, outputKind: output);
            }
            if (arguments.Length is 4 or 5 && arguments[0] is "audio-corpus" or "audio-corpus-s32")
            {
                int streamIndex = int.Parse(arguments[3], System.Globalization.CultureInfo.InvariantCulture);
                ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
                AudioSampleFormat format = arguments[0] switch
                {
                    "audio-corpus" => AudioSampleFormat.Float32,
                    "audio-corpus-s32" => AudioSampleFormat.Signed32,
                    _ => throw new ArgumentOutOfRangeException(nameof(arguments))
                };
                OggReadOptions? oggOptions = null;
                if (arguments.Length == 5)
                {
                    if (arguments[4] != "--compatible")
                    {
                        throw new ArgumentException("The optional audio corpus argument is --compatible.");
                    }
                    oggOptions = new OggReadOptions
                    {
                        ValidationMode = MediaValidationMode.Compatible,
                        WarningHandler = Console.Error.WriteLine
                    };
                }
                return AudioComparison.RunAsync(arguments[1], arguments[2], format, streamIndex, oggOptions);
            }
            if (arguments.Length != 3)
            {
                throw new ArgumentException("Expected operation, input and new output path.");
            }
            return arguments[0] switch
            {
                "audio" => AudioComparison.RunAsync(arguments[1], arguments[2]),
                "alac-encode" => AudioEncodingComparison.RunAsync(arguments[1], arguments[2], new AlacEncoderFactory(), new Mp4WriterFactory()),
                "flac-encode" => AudioEncodingComparison.RunAsync(arguments[1], arguments[2], new FlacEncoderFactory(), new FlacWriterFactory()),
                "flac-ogg-encode" => AudioEncodingComparison.RunAsync(arguments[1], arguments[2], new FlacEncoderFactory(), new OggWriterFactory(1)),
                "video" => VideoComparison.RunAsync(arguments[1], arguments[2]),
                "video-yuv" => VideoComparison.RunAsync(arguments[1], arguments[2], true, VideoComparisonOutput.NativePixels),
                "video-pooled" => VideoComparison.RunAsync(arguments[1], arguments[2], true),
                "ogg" => PacketComparison.RunAsync(arguments[1], arguments[2], new OggReaderFactory()),
                "ivf-packets" => PacketComparison.RunAsync(arguments[1], arguments[2], new IvfReaderFactory(), reportTimestamps: true),
                "av1-annexb" => PacketComparison.RunAsync(arguments[1], arguments[2], new Av1AnnexBReaderFactory()),
                "av1-obu" => PacketComparison.RunAsync(arguments[1], arguments[2], new Av1ObuReaderFactory()),
                "xlsx" => SpreadsheetComparison.RunAsync(arguments[1], arguments[2]),
                "webp" => AnimationComparison.DecodeWebpAsync(arguments[1], arguments[2]),
                "tgs" => AnimationComparison.RenderTgsAsync(arguments[1], arguments[2]),
                _ => throw new ArgumentException("Unknown comparison operation.")
            };
        }
    }
}
