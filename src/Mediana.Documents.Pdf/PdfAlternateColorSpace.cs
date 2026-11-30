// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Documents.Pdf
{
    internal record PdfAlternateColorSpace(string Device, int Inputs, int Outputs, PdfFunction? Function, PdfTintCalculator? Calculator)
    {
        internal int EvaluationCost => Function?.EvaluationCost ?? Calculator!.EvaluationCost;

        internal void Evaluate(ReadOnlySpan<double> input, Span<double> output)
        {
            if (Function is not null) { Function.Evaluate(input[0], output); }
            else { Calculator!.Evaluate(input, output); }
        }
    }
}
