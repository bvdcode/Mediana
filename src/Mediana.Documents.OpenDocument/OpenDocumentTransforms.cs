// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Numerics;
using static Mediana.Documents.OpenDocument.OpenDocumentXml;

namespace Mediana.Documents.OpenDocument
{
    internal static class OpenDocumentTransforms
    {
        internal static Matrix3x2 Parse(string? value)
        {
            Matrix3x2 result = Matrix3x2.Identity;
            ReadOnlySpan<char> remaining = value.AsSpan().Trim();
            for (int count = 0; !remaining.IsEmpty; count++)
            {
                if (count == 32) { throw new InvalidDataException("Excessive OpenDocument transforms."); }
                int start = remaining.IndexOf('('), end = remaining.IndexOf(')');
                if (start < 1 || end < start) { throw new InvalidDataException("Invalid OpenDocument transform."); }
                string name = remaining[..start].Trim().ToString();
                string[] args = Words(remaining[(start + 1)..end].ToString());
                Matrix3x2 matrix = name switch
                {
                    "translate" when args.Length is 1 or 2 => Matrix3x2.CreateTranslation(F(Points(args[0])), args.Length == 2 ? F(Points(args[1])) : 0),
                    "scale" when args.Length is 1 or 2 => Matrix3x2.CreateScale(F(Number(args[0])), F(Number(args.Length == 2 ? args[1] : args[0]))),
                    "rotate" when args.Length == 1 => Matrix3x2.CreateRotation(-F(Number(args[0]))),
                    "matrix" when args.Length == 6 => new(F(Number(args[0])), F(Number(args[1])), F(Number(args[2])),
                        F(Number(args[3])), F(Points(args[4])), F(Points(args[5]))),
                    _ => throw new NotSupportedException("Unsupported OpenDocument transform: " + name)
                };
                result *= matrix;
                remaining = remaining[(end + 1)..].Trim();
            }
            return result;
        }

        internal static string[] Words(string value) => value.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        internal static double Number(string value) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed)
                ? parsed : throw new InvalidDataException("Invalid OpenDocument drawing coordinate.");

        internal static float F(double value) => float.IsFinite((float)value) && Math.Abs(value) <= 1e9
            ? (float)value : throw new InvalidDataException("OpenDocument drawing coordinate exceeds its range.");
    }
}
