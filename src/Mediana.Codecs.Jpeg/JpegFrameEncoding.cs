// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Video;

using Mediana.Formats.Jpeg;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegFrameEncoding : IDisposable
    {
        internal const int BatchCapacity = 16384;
        private const int QuantizationBytes = 128;
        private const int ReciprocalBytes = QuantizationBytes * sizeof(float);
        private readonly VideoFormat format;
        private readonly SampleAspectRatio aspect;
        private readonly int horizontal;
        private readonly int vertical;
        private readonly bool monochrome;
        private readonly WritableMediaBuffer workspace;
        private readonly Memory<byte> quantization;
        private readonly Memory<byte> reciprocals;
        private readonly JpegOutput output;
        private readonly JpegMcuEncoder encoder;
        private readonly JpegEntropyCache? entropy;
        private int x;
        private int y;
        private bool finished;
        private bool disposed;

        internal JpegFrameEncoding(VideoFormat format, JpegEncodingOptions options, MediaBufferAllocator allocator)
        {
            (SampleAspectRatio aspect, bool planar) = ValidateInput(format, options);
            this.format = format;
            this.aspect = aspect;
            (horizontal, vertical, monochrome) = options.ChromaSampling switch
            {
                VideoChromaSampling.Monochrome => (1, 1, true),
                VideoChromaSampling.Sampling444 => (1, 1, false),
                VideoChromaSampling.Sampling422 => (2, 1, false),
                VideoChromaSampling.Sampling420 => (2, 2, false),
                _ => throw new ArgumentOutOfRangeException(nameof(options))
            };
            entropy = options.OptimizeHuffmanTables ? new(allocator, monochrome) : null;
            workspace = allocator.Allocate(BatchCapacity + QuantizationBytes + ReciprocalBytes);
            quantization = workspace.Memory.Slice(BatchCapacity, QuantizationBytes);
            reciprocals = workspace.Memory[(BatchCapacity + QuantizationBytes)..];
            JpegStandardTables.Quantization(options.Quality, quantization.Span);
            Span<float> values = MemoryMarshal.Cast<byte, float>(reciprocals.Span);
            ReadOnlySpan<byte> divisors = quantization.Span;
            for (int index = 0; index < values.Length; index++)
            {
                values[index] = 1f / divisors[(index & 64) + (index & 7) * 8 + (index & 63) / 8];
            }
            output = new(workspace.Memory[..BatchCapacity]);
            encoder = new(horizontal, vertical, monochrome, planar, options.BackgroundColor);
        }

        internal static (SampleAspectRatio Aspect, bool Planar) ValidateInput(VideoFormat format, JpegEncodingOptions options)
        {
            options.Validate();
            if (format.Width > ushort.MaxValue || format.Height > ushort.MaxValue)
            {
                throw new NotSupportedException("JPEG dimensions cannot exceed 65535 samples per axis.");
            }
            SampleAspectRatio aspect = format.SampleAspectRatio
                ?? throw new NotSupportedException("JPEG encoding requires a known sample aspect ratio.");
            if (aspect.Numerator > ushort.MaxValue || aspect.Denominator > ushort.MaxValue)
            {
                throw new NotSupportedException("The sample aspect ratio cannot be represented exactly in the JPEG JFIF density fields.");
            }
            VideoColorInfo color = format.GetColorInterpretation();
            if (format.PixelFormat == VideoPixelFormat.Rgba32 && color == VideoColorInfo.Srgb)
            {
                return (aspect, false);
            }
            if (format.ScanMode == VideoScanMode.Progressive && format.PixelFormat == NativeLayout(options.ChromaSampling) &&
                color == NativeColor(options.ChromaSampling))
            {
                return (aspect, true);
            }
            throw new NotSupportedException("JPEG encoding requires straight sRGB RGBA32 or full-range JFIF component samples with matching subsampling.");
        }

        internal static VideoPixelFormat NativeLayout(VideoChromaSampling sampling) => sampling switch
        {
            VideoChromaSampling.Monochrome => VideoPixelFormat.Gray8,
            VideoChromaSampling.Sampling444 => VideoPixelFormat.Yuv444P8,
            VideoChromaSampling.Sampling422 => VideoPixelFormat.Yuv422P8,
            VideoChromaSampling.Sampling420 => VideoPixelFormat.Yuv420P8,
            _ => throw new ArgumentOutOfRangeException(nameof(sampling))
        };

        internal static VideoColorInfo NativeColor(VideoChromaSampling sampling) => new(ColorPrimaries.Bt709,
            TransferFunction.Srgb, MatrixCoefficients.Bt601, ColorRange.Full, sampling switch
            {
                VideoChromaSampling.Monochrome or VideoChromaSampling.Sampling444 => ChromaLocation.Unspecified,
                VideoChromaSampling.Sampling422 or VideoChromaSampling.Sampling420 => ChromaLocation.Center,
                _ => throw new ArgumentOutOfRangeException(nameof(sampling))
            });

        internal void StartFrame()
        {
            x = y = 0;
            finished = false;
            output.Reset();
            encoder.Reset();
            entropy?.Reset();
        }

        internal bool TryEncodeBatch(VideoFrame input, CancellationToken token, out ReadOnlyMemory<byte> batch)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            batch = default;
            if (finished) { return false; }
            output.BeginBatch();
            bool complete = entropy is null ? EncodeStandardBatch(input, token) : EncodeOptimizedBatch(input, entropy, token);
            if (complete)
            {
                output.FinishEntropy();
                output.Marker(217);
                finished = true;
            }
            batch = output.BytesWritten;
            return true;
        }

        private bool EncodeStandardBatch(VideoFrame input, CancellationToken token)
        {
            if (x == 0 && y == 0)
            {
                JpegEncodingHeaders.Write(output, format, aspect, quantization.Span, horizontal, vertical, monochrome);
            }
            ReadOnlySpan<float> values = MemoryMarshal.Cast<byte, float>(reciprocals.Span);
            JpegStandardEntropySink sink = new(output);
            while (y < format.Height && output.CanWriteMcu)
            {
                token.ThrowIfCancellationRequested();
                encoder.Write(input, x, y, values, sink);
                AdvanceMcu();
            }
            return y >= format.Height;
        }

        private bool EncodeOptimizedBatch(VideoFrame input, JpegEntropyCache cache, CancellationToken token)
        {
            if (x == 0 && y == 0)
            {
                ReadOnlySpan<float> values = MemoryMarshal.Cast<byte, float>(reciprocals.Span);
                JpegCollectingEntropySink sink = new(cache);
                while (y < format.Height)
                {
                    token.ThrowIfCancellationRequested();
                    encoder.Write(input, x, y, values, sink);
                    AdvanceMcu();
                }
                cache.BuildTables();
                JpegEncodingHeaders.Write(output, format, aspect, quantization.Span, horizontal, vertical, monochrome, cache);
            }
            return cache.Replay(output, token);
        }

        private void AdvanceMcu()
        {
            x += horizontal * 8;
            if (x >= format.Width)
            {
                x = 0;
                y += vertical * 8;
            }
        }

        public void Dispose()
        {
            if (disposed) { return; }
            disposed = true;
            try { entropy?.Dispose(); }
            finally { workspace.Dispose(); }
            GC.SuppressFinalize(this);
        }
    }
}
