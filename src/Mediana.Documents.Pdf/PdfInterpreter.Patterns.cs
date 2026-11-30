// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using Mediana.Drawing;

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private readonly Dictionary<(PdfObject Object, Matrix3x2 Basis), PdfTilingPattern> _patterns = [];
        private readonly HashSet<PdfObject> _activePatterns = [];

        private PdfTilingPattern ReadTilingPattern(PdfValue resources, string name, Matrix3x2 basis, int depth)
        {
            PdfObject obj = storage.Object(Get(resources, "Pattern").Get(name), token);
            if (_patterns.TryGetValue((obj, basis), out PdfTilingPattern? cached)) { return cached; }
            if (Get(obj.Value, "PatternType").Integer() != 1 || Get(obj.Value, "PaintType").Integer() != 1)
            { throw new NotSupportedException("Only colored PDF tiling patterns are supported."); }
            int tiling = Get(obj.Value, "TilingType").Integer();
            if (tiling is < 1 or > 3) { throw new InvalidDataException("Invalid PDF pattern tiling type."); }
            PdfValue boundary = Get(obj.Value, "BBox"), matrix = Get(obj.Value, "Matrix");
            double[] box = PdfDocument.Box(boundary);
            double width = box[2] - box[0], height = box[3] - box[1];
            double stepX = Math.Abs(Get(obj.Value, "XStep").Numeric()), stepY = Math.Abs(Get(obj.Value, "YStep").Numeric());
            if (!double.IsFinite(stepX) || !double.IsFinite(stepY) || stepX == 0 || stepY == 0)
            { throw new InvalidDataException("Invalid PDF pattern step."); }
            if (stepX < width || stepY < height) { throw new NotSupportedException("Overlapping PDF pattern cells are not supported."); }
            Matrix3x2 placement = matrix.Kind == PdfValueKind.Null ? basis : Matrix(matrix) * basis;
            if (!Matrix3x2.Invert(placement, out _)) { throw new InvalidDataException("Singular PDF pattern matrix."); }
            if (!_activePatterns.Add(obj)) { throw new InvalidDataException("Recursive PDF tiling pattern."); }
            PdfGraphicsState state = _state;
            int start = _commands.Count;
            try
            {
                _state = new();
                ExecuteNested(obj, Get(obj.Value, "Resources"), Matrix3x2.Identity, depth + 1, boundingBox: boundary);
                PdfTilingPattern result = new(_commands.Skip(start).ToArray(), placement, box[0], box[1], width, height, stepX, stepY);
                _patterns.Add((obj, basis), result);
                return result;
            }
            finally
            {
                _state = state;
                _commands.RemoveRange(start, _commands.Count - start);
                _activePatterns.Remove(obj);
            }
        }
    }
}
