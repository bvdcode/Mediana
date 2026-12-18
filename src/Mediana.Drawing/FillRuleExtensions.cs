// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Drawing
{
    internal static class FillRuleExtensions
    {
        internal static bool IsInside(this FillRule rule, int winding) => rule.NormalizeWinding(winding) != 0;

        internal static int NormalizeWinding(this FillRule rule, int winding) => rule switch
        {
            FillRule.NonZero => winding,
            FillRule.EvenOdd => winding & 1,
            _ => throw new ArgumentOutOfRangeException(nameof(rule))
        };
    }
}
