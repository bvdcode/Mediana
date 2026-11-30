// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Collections.Generic;
using System.Numerics;

namespace Mediana.Drawing
{
    /// <summary>A mutable vector path. Coordinates may use any consistent unit.</summary>
    public partial class VectorPath
    {
        internal List<PathElement> Elements { get; } = new List<PathElement>();

        /// <summary>Gets the number of stored path commands.</summary>
        public int CommandCount => Elements.Count;

        /// <summary>Starts a new contour.</summary>
        public VectorPath MoveTo(float x, float y) => Add(0, new Vector2(x, y));

        /// <summary>Adds a straight segment.</summary>
        public VectorPath LineTo(float x, float y) => Add(1, new Vector2(x, y));

        /// <summary>Adds a quadratic Bezier segment.</summary>
        public VectorPath QuadraticTo(float x1, float y1, float x2, float y2)
        {
            return Add(2, new Vector2(x1, y1), new Vector2(x2, y2));
        }

        /// <summary>Adds a cubic Bezier segment.</summary>
        public VectorPath CubicTo(float x1, float y1, float x2, float y2, float x3, float y3)
        {
            return Add(3, new Vector2(x1, y1), new Vector2(x2, y2), new Vector2(x3, y3));
        }

        /// <summary>Closes the current contour.</summary>
        public VectorPath Close() => Add(4, Vector2.Zero);

        /// <summary>Adds a closed rectangle.</summary>
        public VectorPath Rectangle(float x, float y, float width, float height)
        {
            return MoveTo(x, y).LineTo(x + width, y).LineTo(x + width, y + height).LineTo(x, y + height).Close();
        }

        /// <summary>Adds a closed rectangle with circular corners.</summary>
        public VectorPath RoundedRectangle(float x, float y, float width, float height, float radius)
        {
            if (!float.IsFinite(radius) || radius < 0 || width < 0 || height < 0)
            { throw new ArgumentOutOfRangeException(nameof(radius)); }
            float r = Math.Min(radius, Math.Min(width, height) / 2);
            if (r == 0) { return Rectangle(x, y, width, height); }
            float right = x + width, bottom = y + height, edge = r * .44771525f;
            return MoveTo(x + r, y).LineTo(right - r, y)
                .CubicTo(right - edge, y, right, y + edge, right, y + r).LineTo(right, bottom - r)
                .CubicTo(right, bottom - edge, right - edge, bottom, right - r, bottom).LineTo(x + r, bottom)
                .CubicTo(x + edge, bottom, x, bottom - edge, x, bottom - r).LineTo(x, y + r)
                .CubicTo(x, y + edge, x + edge, y, x + r, y).Close();
        }

        /// <summary>Appends a copy of another path.</summary>
        public VectorPath Append(VectorPath path)
        {
            ArgumentNullException.ThrowIfNull(path);
            Elements.AddRange(path.Elements);
            return this;
        }

        /// <summary>Returns an independently transformed copy.</summary>
        public VectorPath Transform(Matrix3x2 matrix)
        {
            VectorPath? result = new VectorPath();
            foreach (PathElement element in Elements)
            {
                result.Elements.Add(new PathElement(element.Kind,
                    Vector2.Transform(element.First, matrix),
                    Vector2.Transform(element.Second, matrix),
                    Vector2.Transform(element.Third, matrix)));
            }

            return result;
        }

        private VectorPath Add(int kind, Vector2 first, Vector2 second = default, Vector2 third = default)
        {
            Check(first);
            Check(second);
            Check(third);
            Elements.Add(new PathElement(kind, first, second, third));
            return this;
        }

        private static void Check(Vector2 point)
        {
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
            {
                throw new ArgumentOutOfRangeException(nameof(point), "Path coordinates must be finite.");
            }
        }


    }
}
