// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Text;

namespace Mediana.Documents.Pdf
{
    internal class PdfTintCalculator
    {
        private readonly (string Operation, double Number)[] _program;
        private readonly double[] _domain, _range;

        internal PdfTintCalculator(ReadOnlySpan<byte> program, double[] domain, double[] range)
        {
            if (program.Length > 16384) { throw new NotSupportedException("PDF tint calculator exceeds its program limit."); }
            string source = Encoding.ASCII.GetString(program).Trim();
            if (source.Length < 2 || source[0] != '{' || source[^1] != '}')
            { throw new InvalidDataException("PDF tint calculator must be enclosed in braces."); }
            string[] words = source[1..^1].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            _program = new (string, double)[words.Length];
            for (int i = 0; i < words.Length; i++)
            {
                string word = words[i];
                if (double.TryParse(word, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out double number) && double.IsFinite(number))
                { _program[i] = (string.Empty, number); }
                else if (word is "add" or "sub" or "mul" or "div" or "neg" or "dup" or "exch" or "index" or "roll" or "pop" or "cvr")
                { _program[i] = (word, 0); }
                else { throw new NotSupportedException("Unsupported PDF tint calculator operator: " + word); }
            }
            Validate(domain);
            Validate(range);
            _domain = domain;
            _range = range;
        }

        internal int EvaluationCost => _program.Length;

        internal void Evaluate(ReadOnlySpan<double> input, Span<double> output)
        {
            Span<double> stack = stackalloc double[100];
            int count = input.Length;
            for (int i = 0; i < count; i++) { stack[i] = Clamp(input[i], _domain, i); }
            foreach ((string operation, double number) in _program)
            {
                switch (operation)
                {
                    case "": Push(stack, ref count, number); break;
                    case "pop": _ = Pop(stack, ref count); break;
                    case "cvr": Require(count, 1); break;
                    case "neg": Require(count, 1); stack[count - 1] = -stack[count - 1]; break;
                    case "dup": Require(count, 1); Push(stack, ref count, stack[count - 1]); break;
                    case "exch":
                        Require(count, 2);
                        (stack[count - 1], stack[count - 2]) = (stack[count - 2], stack[count - 1]);
                        break;
                    case "index":
                        int index = Integer(Pop(stack, ref count));
                        if (index < 0 || index >= count) { throw new InvalidDataException("Invalid PDF calculator index."); }
                        Push(stack, ref count, stack[count - 1 - index]);
                        break;
                    case "roll":
                        int shift = Integer(Pop(stack, ref count)), length = Integer(Pop(stack, ref count));
                        if (length < 0 || length > count) { throw new InvalidDataException("Invalid PDF calculator roll length."); }
                        if (length == 0 || (shift %= length) == 0) { break; }
                        if (shift < 0) { shift += length; }
                        Span<double> affected = stack.Slice(count - length, length);
                        affected.Reverse();
                        affected[..shift].Reverse();
                        affected[shift..].Reverse();
                        break;
                    default:
                        double right = Pop(stack, ref count);
                        Require(count, 1);
                        double left = stack[count - 1];
                        stack[count - 1] = operation switch
                        {
                            "add" => left + right,
                            "sub" => left - right,
                            "mul" => left * right,
                            "div" when right != 0 => left / right,
                            _ => throw new InvalidDataException("Invalid PDF calculator operation.")
                        };
                        break;
                }
            }
            Require(count, output.Length);
            for (int i = 0; i < output.Length; i++)
            {
                double value = stack[count - output.Length + i];
                if (!double.IsFinite(value)) { throw new InvalidDataException("Non-finite PDF tint result."); }
                output[i] = Clamp(value, _range, i);
            }
        }

        private static double Clamp(double value, double[] limits, int index) =>
            Math.Clamp(value, limits[2 * index], limits[2 * index + 1]);

        private static void Validate(double[] limits)
        {
            for (int i = 0; i < limits.Length; i += 2)
            {
                if (limits[i] > limits[i + 1]) { throw new InvalidDataException("Reversed PDF tint calculator range."); }
            }
        }

        private static int Integer(double value) => value == Math.Truncate(value) && value >= int.MinValue && value <= int.MaxValue
            ? (int)value : throw new InvalidDataException("Expected a PDF calculator integer.");

        private static void Require(int count, int operands)
        {
            if (count < operands) { throw new InvalidDataException("PDF calculator stack underflow."); }
        }

        private static void Push(Span<double> stack, ref int count, double value)
        {
            if (count == stack.Length) { throw new InvalidDataException("PDF calculator stack overflow."); }
            stack[count++] = value;
        }

        private static double Pop(Span<double> stack, ref int count)
        {
            Require(count, 1);
            return stack[--count];
        }
    }
}
