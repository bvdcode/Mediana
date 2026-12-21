// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Core.Video;

namespace Mediana.Processing
{
    /// <summary>Configured native-YUV preparation shared by file encoding and segmented output.
    /// Applies display orientation, explicit precision conversion and optional area scaling.
    /// Borrows the allocator and input frames; returned frames own independent leases.
    /// Calls and disposal must not overlap.</summary>
    public class VideoPreparation : IDisposable
    {
        private readonly Yuv420FrameTransform transform;
        private readonly VideoFormat? interpretedInput;
        private readonly Yuv420Repack? repack;
        private readonly VideoFieldPreparation? fields;
        private readonly RgbaToYuv420? rgb;
        private readonly Yuv420AreaResizer? resizer;
        private bool disposed;
        private int busy;

        public VideoPreparation(VideoFormat inputFormat, VideoDisplayMatrix sourceDisplayMatrix,
            MediaBufferAllocator allocator, VideoPreparationOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(inputFormat);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            if (options.InterlacedField is VideoFieldSelection field && !Enum.IsDefined(field))
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Unknown interlaced field selection.");
            }
            if (options.MaximumWidth is < 2 || options.MaximumHeight is < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Video dimension bounds must be at least two samples.");
            }
            VideoColorInfo? interpretation = options.SourceColorInterpretation;
            if (interpretation is null && options.ColorResolver is not null && inputFormat.ColorDescription is not IccColorDescription)
            {
                VideoColorInfo resolved = VideoColorPolicy.Resolve(inputFormat, options.ColorResolver, options.WarningHandler);
                if (resolved != inputFormat.GetColorInterpretation()) { interpretation = resolved; }
            }
            if (interpretation is not null)
            {
                interpretedInput = new(inputFormat.Width, inputFormat.Height, inputFormat.PixelFormat,
                    interpretation, inputFormat.SampleAspectRatio, null, inputFormat.ScanMode, inputFormat.FullFrameHeight);
            }
            VideoFormat planar = interpretedInput ?? inputFormat;
            if (Yuv420Repack.GetPlanarFormat(planar.PixelFormat) is VideoPixelFormat unpacked)
            {
                repack = new(planar, unpacked, allocator);
                planar = repack.OutputFormat;
            }
            VideoPixelFormat sourcePixels = planar.PixelFormat;
            if (planar.ScanMode != VideoScanMode.Progressive && options.InterlacedField is VideoFieldSelection selection)
            {
                fields = new(planar, selection, allocator, options.WarningHandler);
                planar = fields.OutputFormat;
            }
            if (options.RgbConversion is not null && RgbBytePacking.IsRgb(planar.PixelFormat))
            {
                rgb = new(planar, options.RgbConversion, allocator, options.BackgroundColor);
                planar = rgb.OutputFormat;
            }
            transform = new(planar, sourceDisplayMatrix, options.OutputPixelFormat ?? DefaultOutput(planar.PixelFormat),
                allocator, options.BackgroundColor);
            if (options.WarningHandler is not null && sourcePixels.GetGrayBitDepth() is int grayDepth &&
                transform.OutputFormat.PixelFormat is PlanarVideoPixelFormat grayOutput && grayDepth > grayOutput.BitDepth)
            {
                options.WarningHandler($"Monochrome precision is reduced from {grayDepth} to {grayOutput.BitDepth} bits using rounded conversion.");
            }
            if (options.WarningHandler is not null &&
                sourcePixels is PlanarVideoPixelFormat source &&
                transform.OutputFormat.PixelFormat is PlanarVideoPixelFormat output &&
                (source.BitDepth > output.BitDepth || source.ChromaBitDepth > output.ChromaBitDepth))
            {
                string precision = source.BitDepth == source.ChromaBitDepth && output.BitDepth == output.ChromaBitDepth
                    ? $"from {source.BitDepth} to {output.BitDepth} bits"
                    : $"from luma/chroma {source.BitDepth}/{source.ChromaBitDepth} to {output.BitDepth}/{output.ChromaBitDepth} bits";
                options.WarningHandler($"Source sample precision is reduced {precision} using rounded conversion for the selected output pixel format.");
            }
            VideoFormat geometry = transform.OutputFormat;
            bool align = options.FitEvenDimensions && ((geometry.Width | geometry.Height) & 1) != 0;
            if (align || options.MaximumWidth is not null || options.MaximumHeight is not null)
            {
                (int width, int height) = options.MaximumWidth is null && options.MaximumHeight is null
                    ? (geometry.Width & ~1, geometry.Height & ~1)
                    : options.FitEven(geometry);
                if (width < 2 || height < 2)
                {
                    throw new NotSupportedException("Even output dimensions require at least two samples per axis.");
                }
                if (align)
                {
                    options.WarningHandler?.Invoke($"Fitting {geometry.Width}x{geometry.Height} to {width}x{height} for even output dimensions.");
                }
                resizer = Yuv420AreaResizer.Create(geometry, width, height, allocator);
            }
            OutputFormat = resizer?.OutputFormat ?? transform.OutputFormat;
        }

        private static VideoPixelFormat DefaultOutput(VideoPixelFormat input)
        {
            if (input.GetGrayBitDepth() is int depth) { return Yuv420(depth); }
            if (input is not PlanarVideoPixelFormat planar || planar.ColorModel != PlanarColorModel.Yuv ||
                planar.HorizontalSubsampling == 2 && planar.VerticalSubsampling == 2 && planar.AlphaBitDepth == 0) { return input; }
            if (planar.BitDepth != planar.ChromaBitDepth)
            {
                return new PlanarVideoPixelFormat($"yuv420p{planar.BitDepth}c{planar.ChromaBitDepth}", PlanarColorModel.Yuv,
                    planar.BitDepth, 2, 2, 0, planar.ChromaBitDepth);
            }
            return Yuv420(planar.BitDepth);
        }

        private static VideoPixelFormat Yuv420(int depth) => depth switch
        {
            8 => VideoPixelFormat.Yuv420P8,
            9 => VideoPixelFormat.Yuv420P9,
            10 => VideoPixelFormat.Yuv420P10,
            12 => VideoPixelFormat.Yuv420P12,
            14 => VideoPixelFormat.Yuv420P14,
            16 => VideoPixelFormat.Yuv420P16,
            _ => new PlanarVideoPixelFormat($"yuv420p{depth}", PlanarColorModel.Yuv, depth, 2, 2)
        };

        public VideoFormat OutputFormat { get; }

        public VideoFrame Apply(VideoFrame input, CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ArgumentNullException.ThrowIfNull(input);
                cancellationToken.ThrowIfCancellationRequested();
                using VideoFrame? interpreted = Interpret(input);
                VideoFrame source = interpreted ?? input;
                using VideoFrame? unpacked = repack?.Apply(source, cancellationToken);
                source = unpacked ?? source;
                using VideoFrame? progressive = fields is { RequiresInterpolation: true } preparation
                    ? preparation.Apply(source, cancellationToken) : null;
                source = progressive ?? source;
                using VideoFrame? converted = rgb?.Apply(source, cancellationToken);
                source = converted ?? source;
                if (resizer is null) { return transform.Apply(source, cancellationToken); }
                using VideoFrame transformed = transform.Apply(source, cancellationToken);
                return resizer.ResizeOrRetain(transformed, cancellationToken);
            }
            finally { Volatile.Write(ref busy, 0); }
        }

        private VideoFrame? Interpret(VideoFrame input)
        {
            if (interpretedInput is null) { return null; }
            VideoFormat actual = input.Format;
            if (actual.Width != interpretedInput.Width || actual.Height != interpretedInput.Height ||
                actual.PixelFormat != interpretedInput.PixelFormat || actual.ScanMode != interpretedInput.ScanMode ||
                actual.FullFrameHeight != interpretedInput.FullFrameHeight || actual.SampleAspectRatio != interpretedInput.SampleAspectRatio)
            {
                throw new NotSupportedException("The input frame differs from the configured video preparation geometry.");
            }
            return input.WithFormat(interpretedInput);
        }

        public void Dispose()
        {
            Enter();
            try
            {
                disposed = true;
                resizer?.Dispose();
            }
            finally { Volatile.Write(ref busy, 0); }
            GC.SuppressFinalize(this);
        }

        private void Enter()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0)
            {
                throw new InvalidOperationException("Concurrent video preparation operations are not supported.");
            }
        }
    }
}
