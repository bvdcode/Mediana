// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Drawing;
using System.Numerics;

namespace Mediana.Documents.Word
{
    /// <summary>Managed Word pagination and direct page rasterization, without intermediate document formats.</summary>
    public static class WordRenderer
    {
        /// <summary>Resolves fonts and paginates once. The returned layout supports concurrent independent rendering.</summary>
        public static WordLayout Layout(WordDocument document, WordLayoutOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(document);
            options ??= new();
            if (options.MaximumPages <= 0 || options.MaximumGlyphs <= 0 || options.MaximumPathCommands <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options));
            }
            cancellationToken.ThrowIfCancellationRequested();
            HashSet<string> warnings = new(document.Warnings, StringComparer.Ordinal);
            WordFonts fonts = new(options, warnings, cancellationToken);
            WordTextLayouter text = new(fonts, cancellationToken);
            WordFlowBuilder flow = new(text, cancellationToken);
            WordMarginLayout margins = new(flow);
            WordPaginator paginator = new(options.MaximumPages, cancellationToken, margins);
            IReadOnlyList<WordPaginatedPage> body = paginator.Paginate(document.Sections, flow);
            List<WordLayoutPage> pages = [];
            for (int index = 0; index < body.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                WordPaginatedPage page = body[index];
                WordSection section = page.Section;
                WordPageGeometry geometry = section.Geometry;
                List<WordPaint> commands = new(page.Paint);
                if (!page.Blank)
                {
                    if (margins.Place(section, page.FirstInSection, index, false) is WordGroupPaint header) { commands.Add(header); }
                    if (margins.Place(section, page.FirstInSection, index, true) is WordGroupPaint footer) { commands.Add(footer); }
                }
                WordPaint[] behind = PlaceAnchors(true);
                WordPaint[] above = PlaceAnchors(false);
                pages.Add(new(section.PageSize, Array.AsReadOnly<WordPaint>([.. behind, .. commands, .. above])));

                WordPaint[] PlaceAnchors(bool behindText) => WordAnchorPaint.Collect(commands)
                    .Where(item => item.Drawing.Anchor.Behind == behindText).OrderBy(item => item.Drawing.Anchor.Order).Select(item =>
                    {
                        (double x, double y) = item.Drawing.Place(geometry, item.ParagraphY);
                        return (WordPaint)new WordGroupPaint(item.Drawing.Paint, x, y);
                    }).ToArray();
            }
            return new(pages.AsReadOnly(), Array.AsReadOnly(warnings.ToArray()));
        }

        /// <summary>Renders a one-based page from a reusable layout. The caller owns and disposes the returned pixels.
        /// Output, supersampling surfaces and decoded pictures share the supplied allocation budget.</summary>
        public static async ValueTask<PixelBuffer> RenderAsync(WordLayout layout, int pageNumber, WordRenderOptions? options = null,
            CancellationToken cancellationToken = default, MediaBufferAllocator? allocator = null)
        {
            ArgumentNullException.ThrowIfNull(layout);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageNumber);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(pageNumber, layout.PageCount);
            options ??= new();
            if (options.MaximumImagePixels <= 0) { throw new ArgumentOutOfRangeException(nameof(options)); }
            WordPageSize size = layout.GetPageSize(pageNumber);
            PageRasterPlan plan = PageRasterPlan.Create(size.Width, size.Height, options);
            cancellationToken.ThrowIfCancellationRequested();
            foreach (string warning in layout.Warnings) { options.WarningHandler?.Invoke(warning); }
            cancellationToken.ThrowIfCancellationRequested();
            allocator ??= new(long.MaxValue);
            PixelBuffer output = new(plan.Width, plan.Height, allocator);
            bool completed = false;
            try
            {
                int samples = options.Supersampling;
                using PixelBuffer? supersampled = samples == 1 ? null : new(plan.Width * samples, plan.Height * samples, allocator);
                PixelBuffer surface = supersampled ?? output;
                surface.Clear(options.Background);
                RasterCanvas canvas = new(surface);
                using WordPageRasterizer rasterizer = new(canvas, allocator, options, cancellationToken);
                await rasterizer.DrawAsync(layout.Pages[pageNumber - 1].Paint, Matrix3x2.CreateScale((float)(plan.Scale * samples)));
                cancellationToken.ThrowIfCancellationRequested();
                supersampled?.DownsampleTo(output, samples, cancellationToken);
                completed = true;
                return output;
            }
            finally
            {
                if (!completed) { output.Dispose(); }
            }
        }

        /// <summary>Paginates and renders one page. Reuse <see cref="Layout"/> when rendering multiple pages.</summary>
        public static ValueTask<PixelBuffer> RenderAsync(WordDocument document, int pageNumber, WordRenderOptions? options = null,
            WordLayoutOptions? layoutOptions = null, CancellationToken cancellationToken = default, MediaBufferAllocator? allocator = null) =>
            RenderAsync(Layout(document, layoutOptions, cancellationToken), pageNumber, options, cancellationToken, allocator);
    }
}
