// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Drawing;
using Mediana.Imaging;

namespace Mediana.Documents.Word
{
    internal static class WordPageImage
    {
        internal static async ValueTask<VideoFrame> RenderAsync(WordDocument document, ImageDecodeRequest request,
            MediaBufferAllocator allocator, WordLayoutOptions? layoutOptions, WordRenderOptions? renderOptions, CancellationToken token)
        {
            WordLayoutOptions settings = await SettingsAsync(request, layoutOptions, token).ConfigureAwait(false);
            WordLayout layout = WordRenderer.Layout(document, settings, token);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(request.PageIndex, layout.PageCount, nameof(request.PageIndex));
            return await RenderAsync(layout, request.PageIndex + 1, request, allocator, renderOptions, token).ConfigureAwait(false);
        }

        internal static async ValueTask<WordLayoutOptions> SettingsAsync(ImageDecodeRequest request, WordLayoutOptions? options, CancellationToken token)
        {
            WordLayoutOptions settings = options ?? new();
            return request.Resources is not null && await request.Resources.GetAsync<TextOptions>(token).ConfigureAwait(false) is TextOptions text
                ? settings with { Text = text } : settings;
        }

        internal static async ValueTask<VideoFrame> RenderAsync(WordLayout layout, int page, ImageDecodeRequest request,
            MediaBufferAllocator allocator, WordRenderOptions? renderOptions, CancellationToken token)
        {
            WordRenderOptions rendering = (renderOptions ?? new()) with
            {
                Images = request.Images ?? renderOptions?.Images ?? ImageResources.DefaultDecoders,
                WarningHandler = renderOptions?.WarningHandler + request.WarningHandler
            };
            using PixelBuffer pixels = await WordRenderer.RenderAsync(layout, page, rendering, token, allocator).ConfigureAwait(false);
            return pixels.PublishVideoFrame(token);
        }
    }
}
