// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace Mediana.Drawing
{
    public partial class VectorPath
    {
        /// <summary>Combines filled paths by splitting a planar edge arrangement and tracing its boundary.
        /// Curves use the supplied user-unit tolerance. Work is bounded to 16,384 flattened edges and two million candidate intersections.</summary>
        public VectorPath Combine(VectorPath other, PathBooleanOperation operation, FillRule rule = FillRule.NonZero, float tolerance = .1f, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(other);
            if (!Enum.IsDefined(operation)) { throw new ArgumentOutOfRangeException(nameof(operation)); }
            if (!Enum.IsDefined(rule)) { throw new ArgumentOutOfRangeException(nameof(rule)); }
            if (!float.IsFinite(tolerance) || tolerance <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(tolerance));
            }

            return new PathArrangement(this, other, operation, rule, tolerance, cancellationToken).Build();
        }
    }
}
