// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Xml.Linq;

namespace Mediana.Documents.OpenXml
{
    /// <summary>DrawingML rectangle defined by signed offsets from the four edges.</summary>
    public readonly record struct OpenXmlRelativeRectangle(double Left, double Top, double Right, double Bottom)
    {
        public double Width => 1 - Left - Right;
        public double Height => 1 - Top - Bottom;

        public static OpenXmlRelativeRectangle Read(XElement? element)
        {
            OpenXmlRelativeRectangle result = new(Offset("l"), Offset("t"), Offset("r"), Offset("b"));
            if (!(result.Width > 0 && result.Height > 0) || !double.IsFinite(result.Width) || !double.IsFinite(result.Height))
            { throw new InvalidDataException("Invalid DrawingML relative rectangle."); }
            return result;

            double Offset(string name) => (string?)element?.Attribute(name) is string value ? OpenXmlMeasurement.ToRatio(value) : 0;
        }
    }
}
