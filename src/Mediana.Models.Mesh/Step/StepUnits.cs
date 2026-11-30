// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Models.Mesh
{
    internal static class StepUnits
    {
        internal static double Millimetres(StepDocument part, int context)
        {
            StepSyntax args = part.Parameters(part.Get(context));
            args.Require((byte)'(');
            List<int>? units = null;
            while (!args.Take((byte)')'))
            {
                if (args.Word().SequenceEqual("GLOBAL_UNIT_ASSIGNED_CONTEXT"u8))
                {
                    if (units is not null) { throw args.Error("Duplicate unit context."); }
                    args.Require((byte)'(');
                    units = args.References();
                    args.Require((byte)')');
                }
                else
                {
                    args.SkipList();
                }
            }

            double? length = null;
            if (units is not null)
            {
                foreach (int unit in units)
                {
                    if (ReadLength(part, unit) is not double scale) { continue; }
                    if (length.HasValue) { throw new InvalidDataException("STEP context declares more than one length unit."); }
                    length = scale;
                }
            }
            return length ?? throw new NotSupportedException("STEP preview requires a supported length unit.");
        }

        private static double? ReadLength(StepDocument part, int unit, bool allowConversion = true)
        {
            StepEntity entity = part.Get(unit);
            if (!part.Name(entity).IsEmpty) { return null; }
            StepSyntax args = part.Parameters(entity);
            args.Require((byte)'(');
            bool isLength = false;
            double? millimetres = null;
            int? conversion = null;
            while (!args.Take((byte)')'))
            {
                ReadOnlySpan<byte> kind = args.Word();
                if (kind.SequenceEqual("LENGTH_UNIT"u8))
                {
                    isLength = true;
                    args.SkipList();
                }
                else if (kind.SequenceEqual("SI_UNIT"u8))
                {
                    args.Require((byte)'(');
                    ReadOnlySpan<byte> prefix = args.Take((byte)'$') ? [] : args.Enumeration();
                    args.Require((byte)',');
                    if (args.Enumeration().SequenceEqual("METRE"u8)) { millimetres = Factor(prefix); }
                    args.Require((byte)')');
                }
                else if (kind.SequenceEqual("CONVERSION_BASED_UNIT"u8))
                {
                    args.Require((byte)'(');
                    args.String();
                    args.Require((byte)',');
                    conversion = args.Reference();
                    args.Require((byte)')');
                }
                else
                {
                    args.SkipList();
                }
            }
            if (!isLength) { return null; }
            if (allowConversion && conversion is int ratio)
            {
                return ReadConversion(part, ratio);
            }
            return millimetres ?? throw new NotSupportedException("STEP length unit must use a supported SI metre prefix.");
        }

        private static double ReadConversion(StepDocument part, int ratio)
        {
            StepSyntax args = part.Arguments(ratio, "LENGTH_MEASURE_WITH_UNIT"u8);
            if (!args.Word().SequenceEqual("LENGTH_MEASURE"u8)) { throw args.Error("Expected a length measure."); }
            args.Require((byte)'(');
            double factor = args.Real();
            args.Require((byte)')');
            args.Require((byte)',');
            double? unit = ReadLength(part, args.Reference(), allowConversion: false);
            args.Require((byte)')');
            if (unit is not double basis) { throw args.Error("Length conversion must refer to a length unit."); }
            double scale = factor * basis;
            if (!double.IsFinite(scale) || scale <= 0) { throw args.Error("Invalid length conversion factor."); }
            return scale;
        }

        private static double Factor(ReadOnlySpan<byte> prefix)
        {
            if (prefix.IsEmpty) { return 1000; }
            if (prefix.SequenceEqual("MILLI"u8)) { return 1; }
            if (prefix.SequenceEqual("CENTI"u8)) { return 10; }
            if (prefix.SequenceEqual("DECI"u8)) { return 100; }
            if (prefix.SequenceEqual("MICRO"u8)) { return 0.001; }
            if (prefix.SequenceEqual("NANO"u8)) { return 0.000001; }
            if (prefix.SequenceEqual("KILO"u8)) { return 1_000_000; }
            throw new NotSupportedException("Unsupported STEP SI length prefix.");
        }
    }
}
