// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Webp;
using Mediana.Containers.Mp4;
using Mediana.Core.Timing;

namespace Mediana
{
    /// <summary>Automatic file operations. Streams remain open. Seekable inputs are read from their current
    /// position without moving it. Forward-only input is consumed once into a temporary file.</summary>
    public static partial class MediaFile
    {
        public static async ValueTask<MediaInfo> ProbeAsync(Stream input, CancellationToken cancellationToken = default,
            Action<string>? warningHandler = null)
        {
            await using MediaInput file = await MediaInput.OpenAsync(input, cancellationToken).ConfigureAwait(false);
            MediaCatalog catalog = new(warningHandler);
            MediaEngine engine = catalog.AddMetadata(catalog.AddVisuals(catalog.AddContainers(new()))).Build();
            return await engine.ProbeAsync(file.Source, cancellationToken: cancellationToken).ConfigureAwait(false);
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
                    Request = new() { PageIndex = options.PageIndex, Time = new MediaTimestamp(time.Ticks, TimeBase.TimeSpanTicks) }
                }
            };
            await using MediaInput file = await MediaInput.OpenAsync(input, cancellationToken).ConfigureAwait(false);
            MediaCatalog catalog = new(options.WarningHandler, Mp4TimestampMode.LinearMovie);
            MediaEngine engine = catalog.AddVisuals(catalog.AddVideoDecoders(catalog.AddContainers(new()))).Build();
            return await engine.ExportPreviewAsync(file.Source, destination, encoder, file.Allocator, export, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
