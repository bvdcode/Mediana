// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using Mediana.Codecs;
using Mediana.Codecs.Webp;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana
{
    /// <summary>Automatic file operations. Streams remain open. Seekable inputs are read from their current
    /// position without moving it. Forward-only input is consumed once into a temporary file.</summary>
    public static partial class MediaFile
    {
        public static ValueTask<MediaInfo> ProbeAsync(Stream input, CancellationToken cancellationToken = default,
            Action<string>? warningHandler = null) => ProbeAsync(input, new MediaOpenOptions(), cancellationToken, warningHandler);

        /// <summary>Inspects the input with one buffer budget for read-ahead, recognition and metadata parsing.</summary>
        [OverloadResolutionPriority(1)]
        public static async ValueTask<MediaInfo> ProbeAsync(Stream input, MediaOpenOptions? options,
            CancellationToken cancellationToken = default, Action<string>? warningHandler = null)
        {
            options ??= new();
            options.Validate();
            await using MediaInput file = await MediaInput.OpenAsync(input, cancellationToken, options.BufferBudgetBytes).ConfigureAwait(false);
            MediaEngine engine = MediaCatalog.Probe(warningHandler);
            try
            {
                return await engine.ProbeCoreAsync(file.Source, file.Allocator, options, cancellationToken).ConfigureAwait(false);
            }
            catch (NotSupportedException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported)
            {
                throw Unsupported("Metadata inspection", error);
            }
        }

        /// <summary>Writes one frame or zero-based document page. The dimensions bound the displayed image.</summary>
        public static async Task<VisualExportResult> ExtractFrameAsync(Stream input, Stream destination,
            TimeSpan time = default, MediaFrameOptions? options = null, CancellationToken cancellationToken = default)
        {
            MediaInput.ValidateDestination(input, destination);
            ArgumentOutOfRangeException.ThrowIfLessThan(time, TimeSpan.Zero);
            options ??= new();
            IImageEncoder encoder = options.Format switch
            {
                MediaFrameFormat.Png => ImageEncoders.Png(new(Quality: options.Quality)),
                MediaFrameFormat.Jpeg => ImageEncoders.Jpeg(new(Quality: options.Quality)),
                MediaFrameFormat.Webp => new WebpImageEncoder(ImageEncoders.Webp(new(
                    options.Quality.HasValue ? ImageCompressionMode.Lossy : ImageCompressionMode.Lossless, options.Quality))),
                _ => throw new ArgumentOutOfRangeException(nameof(options))
            };
            VisualExportOptions export = new()
            {
                MaximumWidth = options.MaximumWidth,
                MaximumHeight = options.MaximumHeight,
                WarningHandler = options.WarningHandler,
                Input = new()
                {
                    StreamIndex = options.StreamIndex,
                    Media = new() { ClipVideoToPresentationRange = true },
                    Request = new() { PageIndex = options.PageIndex, Time = new MediaTimestamp(time.Ticks, TimeBase.TimeSpanTicks) }
                }
            };
            await using MediaInput file = await MediaInput.OpenAsync(input, cancellationToken, options.BufferBudgetBytes).ConfigureAwait(false);
            MediaEngine engine = MediaCatalog.Preview(options.WarningHandler);
            try
            {
                return await engine.ExportPreviewAsync(file.Source, destination, encoder, file.Allocator, export, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (NotSupportedException error) when (MediaReadErrors.Classify(error) == MediaReadErrorKind.Unsupported)
            {
                throw Unsupported("Frame extraction", error);
            }
        }

        private static NotSupportedException Unsupported(string operation, NotSupportedException error)
        {
            string message = $"{operation} is unavailable. {error.Message}";
            System.Diagnostics.Trace.TraceError("{0}", message);
            return new(message, error);
        }
    }
}
