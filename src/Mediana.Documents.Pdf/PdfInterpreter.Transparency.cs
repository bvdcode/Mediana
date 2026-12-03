// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal partial class PdfInterpreter
    {
        private PdfBlendSpace _groupColor = PdfBlendSpace.Rgb;
        private bool InGrayGroup => _groupColor == PdfBlendSpace.Gray;

        private void PageGroup(PdfValue group, PdfValue resources)
        {
            if (group.Kind == PdfValueKind.Null || !TransparencyGroup(group)) { return; }
            _groupColor = GroupColor(group, resources);
            _ = GroupFlag(group, "I");
            if (GroupFlag(group, "K")) { _unsupported.Add("Knockout page group"); }
        }

        private GroupCommand CaptureGroup(PdfObject obj, PdfValue resources, System.Numerics.Matrix3x2 transform,
            int depth, PdfValue group, PdfBlendSpace? maskColor = null)
        {
            if (!TransparencyGroup(group)) { throw new NotSupportedException("Unknown PDF group subtype."); }
            bool isolated = GroupFlag(group, "I"), knockout = GroupFlag(group, "K");
            PdfBlendSpace color = maskColor ?? GroupColor(group, resources);
            PdfGraphicsState saved = _state;
            PdfBlendSpace savedColor = _groupColor;
            int start = _commands.Count;
            try
            {
                _groupColor = color;
                _state = _state with { FillAlpha = 1, StrokeAlpha = 1, Blend = Mediana.Drawing.ColorBlendMode.Normal, SoftMask = null };
                ExecuteNested(obj, resources, transform, depth + 1, boundingBox: Get(obj.Value, "BBox"));
                return new GroupCommand(_commands.Skip(start).ToArray(), maskColor.HasValue ? 1 : saved.FillAlpha,
                    maskColor.HasValue ? Mediana.Drawing.ColorBlendMode.Normal : saved.Blend, isolated, knockout, color == PdfBlendSpace.Gray);
            }
            finally
            {
                _commands.RemoveRange(start, _commands.Count - start);
                _state = saved;
                _groupColor = savedColor;
            }
        }

        private bool TransparencyGroup(PdfValue group)
        {
            if (group.Kind != PdfValueKind.Dictionary) { throw new InvalidDataException("PDF Group requires a dictionary."); }
            if (Get(group, "S").Name() == "Transparency") { return true; }
            _unsupported.Add("Unknown transparency group subtype");
            return false;
        }

        private bool GroupFlag(PdfValue group, string key)
        {
            PdfValue value = Get(group, key);
            if (value.Kind is not (PdfValueKind.Null or PdfValueKind.Boolean)) { throw new InvalidDataException("PDF group flags require booleans."); }
            return value.Number != 0;
        }
    }
}
