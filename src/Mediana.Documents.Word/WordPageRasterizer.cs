// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Drawing;
using Mediana.Imaging;
using System.Numerics;

namespace Mediana.Documents.Word
{
    internal class WordPageRasterizer(RasterCanvas canvas, MediaBufferAllocator allocator, WordRenderOptions options,
        CancellationToken token) : IDisposable
    {
        private readonly Dictionary<(string Part, int Width, int Height), VideoFrame> _images = [];

        internal async ValueTask DrawAsync(IReadOnlyList<WordPaint> paint, Matrix3x2 transform)
        {
            foreach (WordPaint item in paint)
            {
                token.ThrowIfCancellationRequested();
                switch (item)
                {
                    case WordFootnotePaint or WordAnchorPaint: break;
                    case WordUnsupportedPaint unsupported: throw new NotSupportedException(unsupported.Reason);
                    case WordShapePaint shape:
                        if (shape.Fill is Rgba32 shapeFill) { canvas.FillPath(shape.Path, shapeFill, transform, cancellationToken: token); }
                        if (shape.Stroke is Rgba32 shapeStroke)
                        { canvas.StrokePath(shape.Path, shapeStroke, shape.Pen ?? new StrokeStyle { Width = (float)shape.StrokeWidth }, transform, cancellationToken: token); }
                        break;
                    case WordGlyphPaint glyph:
                        Matrix3x2 glyphTransform = Matrix3x2.CreateScale((float)glyph.Scale, (float)-glyph.Scale)
                            * Matrix3x2.CreateTranslation((float)glyph.X, (float)glyph.Baseline) * transform;
                        canvas.FillPath(glyph.Path, glyph.Color, glyphTransform, cancellationToken: token);
                        break;
                    case WordRectanglePaint rectangle:
                        if (rectangle.Width > 0 && rectangle.Height > 0)
                        {
                            VectorPath path = new VectorPath().Rectangle((float)rectangle.X, (float)rectangle.Y, (float)rectangle.Width, (float)rectangle.Height);
                            canvas.FillPath(path, rectangle.Color, transform, cancellationToken: token);
                        }
                        break;
                    case WordImagePaint image:
                        await DrawPictureAsync(image, transform);
                        break;
                    case WordTransformPaint transformed:
                        await DrawAsync(transformed.Children, transformed.Transform * transform);
                        break;
                    case WordInlineGraphicPaint graphic:
                        graphic.Graphic.Draw(canvas, Matrix3x2.CreateScale((float)graphic.Size)
                            * Matrix3x2.CreateTranslation((float)graphic.X, (float)graphic.Top) * transform, token);
                        break;
                    case WordGroupPaint group:
                        Matrix3x2 placed = Matrix3x2.CreateTranslation((float)group.X, (float)group.Y) * transform;
                        bool clipped = group.ClipWidth.HasValue && group.ClipHeight.HasValue;
                        if (clipped) { canvas.Save(); }
                        try
                        {
                            if (clipped)
                            {
                                VectorPath clip = new VectorPath().Rectangle(0, 0, (float)group.ClipWidth!.Value, (float)group.ClipHeight!.Value);
                                canvas.ClipPath(clip, placed, cancellationToken: token);
                            }
                            await DrawAsync(group.Children, placed);
                        }
                        finally
                        {
                            if (clipped) { canvas.Restore(); }
                        }
                        break;
                    default: throw new NotSupportedException("Unsupported Word paint command.");
                }
            }
        }

        private async ValueTask DrawPictureAsync(WordImagePaint image, Matrix3x2 transform)
        {
            WordPicture picture = image.Picture;
            double width = picture.Width / picture.Crop.Width, height = picture.Height / picture.Crop.Height;
            double x = image.X - width * picture.Crop.Left, y = image.Y - height * picture.Crop.Top;
            if (!float.IsFinite((float)width) || !float.IsFinite((float)height) || !float.IsFinite((float)x) || !float.IsFinite((float)y))
            { throw new InvalidDataException("Invalid Word picture crop geometry."); }
            VideoFrame pixels = await ImageAsync(picture, width, height, transform);
            Matrix3x2 imageTransform = Matrix3x2.CreateScale((float)(width / pixels.Format.Width), (float)(height / pixels.Format.Height))
                * Matrix3x2.CreateTranslation((float)x, (float)y) * transform;
            if (picture.Crop == default)
            {
                canvas.DrawImage(pixels, imageTransform, cancellationToken: token);
                return;
            }
            canvas.Save();
            try
            {
                VectorPath clip = new VectorPath().Rectangle((float)image.X, (float)image.Y, (float)picture.Width, (float)picture.Height);
                canvas.ClipPath(clip, transform, cancellationToken: token);
                canvas.DrawImage(pixels, imageTransform, cancellationToken: token);
            }
            finally { canvas.Restore(); }
        }

        private async ValueTask<VideoFrame> ImageAsync(WordPicture picture, double sourceWidth, double sourceHeight, Matrix3x2 transform)
        {
            double scale = Math.Sqrt(transform.M11 * transform.M11 + transform.M12 * transform.M12);
            int width = (int)Math.Clamp(Math.Ceiling(sourceWidth * scale), 1, int.MaxValue);
            int height = (int)Math.Clamp(Math.Ceiling(sourceHeight * scale), 1, int.MaxValue);
            if (_images.TryGetValue((picture.PartName, width, height), out VideoFrame? existing)) { return existing; }
            ImageDecodeRequest request = new()
            {
                MaximumPixels = options.MaximumImagePixels,
                PreferredWidth = width,
                PreferredHeight = height,
                WarningHandler = options.WarningHandler
            };
            ReadOnlyMemory<byte> encoded = picture.Encoded ?? throw new InvalidDataException("Word picture part is missing: " + picture.PartName);
            VideoFrame frame = await ImageResources.DecodeAsync(encoded, options.Images, request,
                allocator, options.ImageColorResolver, token);
            bool retained = false;
            try
            {
                _images.Add((picture.PartName, width, height), frame);
                retained = true;
                return frame;
            }
            finally
            {
                if (!retained) { frame.Dispose(); }
            }
        }

        public void Dispose()
        {
            foreach (VideoFrame frame in _images.Values) { frame.Dispose(); }
            _images.Clear();
        }
    }
}
