// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Codecs.Lagarith
{
    internal static class LagarithPlaneEntropy
    {
        internal static bool Decode(ReadOnlySpan<byte> source, Span<byte> samples, int width, bool bottomUp,
            CancellationToken cancellationToken)
        {
            if (source.Length < 2)
            {
                throw new InvalidDataException("The Lagarith plane header is truncated.");
            }
            byte mode = source[0];
            switch (mode)
            {
                case 255:
                    samples.Fill(source[1]);
                    return false;
                case 4:
                    CopyRows(source[1..], samples, width, bottomUp, cancellationToken);
                    return true;
                case > 4 and < 8:
                    LagarithByteSymbols bytes = new(source[1..]);
                    ReadRows(ref bytes, samples, width, bottomUp, mode - 4, cancellationToken);
                    return true;
                case < 4:
                    DecodeRange(source, samples, width, bottomUp, mode, cancellationToken);
                    return true;
                default:
                    throw new InvalidDataException("The Lagarith plane uses an unknown entropy mode.");
            }
        }

        private static void DecodeRange(ReadOnlySpan<byte> source, Span<byte> samples, int width, bool bottomUp,
            int escapes, CancellationToken cancellationToken)
        {
            int header = 1;
            if (escapes != 0)
            {
                header += sizeof(uint);
                if (source.Length <= header)
                {
                    throw new InvalidDataException("The Lagarith run-coded length is truncated.");
                }
                uint length = BinaryPrimitives.ReadUInt32LittleEndian(source[1..]);
                if (length == 0 || length >= (uint)samples.Length)
                {
                    throw new InvalidDataException("The Lagarith run-coded length is outside its plane.");
                }
            }
            ReadOnlySpan<byte> coded = source[header..];
            Span<uint> cumulative = stackalloc uint[LagarithProbabilityModel.Symbols + 1];
            Span<byte> buckets = stackalloc byte[LagarithProbabilityModel.Buckets];
            LagarithProbabilityModel model = LagarithProbabilityModel.Read(coded, cumulative, buckets);
            LagarithRangeDecoder symbols = new(coded[model.HeaderBytes..], cumulative, buckets, model.Precision);
            ReadRows(ref symbols, samples, width, bottomUp, escapes, cancellationToken);
        }

        private static void CopyRows(ReadOnlySpan<byte> source, Span<byte> samples, int width, bool bottomUp,
            CancellationToken cancellationToken)
        {
            if (source.Length < samples.Length)
            {
                throw new InvalidDataException("The uncompressed Lagarith plane is truncated.");
            }
            int rows = samples.Length / width;
            for (int row = 0; row < rows; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                source.Slice(row * width, width).CopyTo(Row(samples, width, row, rows, bottomUp));
            }
        }

        private static void ReadRows<TSymbols>(ref TSymbols symbols, scoped Span<byte> samples, int width, bool bottomUp,
            int escapes, CancellationToken cancellationToken)
            where TSymbols : ILagarithSymbolReader, allows ref struct
        {
            int rows = samples.Length / width;
            int zeroPrefix = 0;
            int zerosRemaining = 0;
            for (int row = 0; row < rows; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<byte> line = Row(samples, width, row, rows, bottomUp);
                if (escapes == 0)
                {
                    for (int x = 0; x < line.Length; x++)
                    {
                        line[x] = symbols.ReadSymbol();
                    }
                    continue;
                }
                int position = AppendZeros(line, 0, ref zerosRemaining);
                while (position < line.Length)
                {
                    byte value = symbols.ReadSymbol();
                    line[position++] = value;
                    if (value != 0)
                    {
                        zeroPrefix = 0;
                    }
                    else if (++zeroPrefix == escapes)
                    {
                        int run = (sbyte)symbols.ReadSymbol();
                        zerosRemaining = (run << 1) ^ (run >> 31);
                        zeroPrefix = 0;
                        position = AppendZeros(line, position, ref zerosRemaining);
                    }
                }
            }
            if (zerosRemaining != 0)
            {
                throw new InvalidDataException("A Lagarith run exceeds the decoded plane.");
            }
        }

        private static int AppendZeros(Span<byte> line, int position, ref int remaining)
        {
            int count = Math.Min(remaining, line.Length - position);
            line.Slice(position, count).Clear();
            remaining -= count;
            return position + count;
        }

        private static Span<byte> Row(Span<byte> samples, int width, int row, int rows, bool bottomUp) =>
            samples.Slice((bottomUp ? rows - row - 1 : row) * width, width);
    }
}
