// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Drawing;

namespace Mediana.Documents.Pdf
{
    internal record TilingFillCommand(VectorPath Path, FillRule Rule, PdfTilingPattern Pattern, float Opacity, ColorBlendMode Blend) : IPdfDrawCommand
    {
        public void Draw(RasterCanvas canvas, PdfDrawingContext context)
        {
            if (Opacity == 0) { return; }
            Matrix3x2 matrix = Pattern.Matrix * context.Device;
            double horizontal = Vector2.TransformNormal(Vector2.UnitX, matrix).Length();
            double vertical = Vector2.TransformNormal(Vector2.UnitY, matrix).Length();
            int width = Dimension(Pattern.Width, horizontal), height = Dimension(Pattern.Height, vertical);
            using PixelBuffer tile = new(width, height, context.Allocator);
            tile.Clear(default);
            Matrix3x2 device = Matrix3x2.CreateTranslation((float)-Pattern.X, (float)-Pattern.Y)
                * Matrix3x2.CreateScale((float)(width / Pattern.Width), (float)(height / Pattern.Height));
            using PdfDrawingContext child = new(device, width, height, context.Allocator, context.Token);
            RasterCanvas cell = new(tile);
            foreach (IPdfDrawCommand command in Pattern.Commands)
            {
                context.Token.ThrowIfCancellationRequested();
                command.Draw(cell, child);
            }
            canvas.Save();
            try
            {
                canvas.ClipPath(Path, context.Device, Rule, context.Token);
                canvas.DrawShader(Sample, matrix, Blend, context.Token);
            }
            finally { canvas.Restore(); }

            Rgba32 Sample(Vector2 point)
            {
                double x = point.X - Pattern.X, y = point.Y - Pattern.Y;
                x -= Math.Floor(x / Pattern.StepX) * Pattern.StepX;
                y -= Math.Floor(y / Pattern.StepY) * Pattern.StepY;
                if (x < 0 || y < 0 || x >= Pattern.Width || y >= Pattern.Height) { return default; }
                int column = Math.Min((int)(x * width / Pattern.Width), width - 1);
                int row = Math.Min((int)(y * height / Pattern.Height), height - 1);
                Rgba32 color = tile[column, row];
                return color with { A = (byte)Math.Round(color.A * Opacity) };
            }
        }

        private static int Dimension(double length, double scale)
        {
            double pixels = Math.Ceiling(length * scale);
            if (!double.IsFinite(pixels) || pixels > 8192) { throw new InvalidDataException("PDF pattern cell exceeds its raster size limit."); }
            return Math.Max(1, (int)pixels);
        }
    }
}
