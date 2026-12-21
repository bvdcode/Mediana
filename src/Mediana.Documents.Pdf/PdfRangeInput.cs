// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.IO;

namespace Mediana.Documents.Pdf
{
    internal class PdfRangeInput(IRandomAccessByteSource source, int length, PdfBudget budget)
    {
        internal int Length => length;

        internal async ValueTask<byte[]> ReadAsync(int offset, int count, CancellationToken token)
        {
            CheckRange(offset, count);
            if (count > Array.MaxLength) { throw new InvalidDataException("PDF range exceeds the supported array size."); }
            byte[] data = new byte[count];
            await source.ReadRequiredAtAsync(offset, data, token).ConfigureAwait(false);
            return data;
        }

        internal void CheckRange(int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > length - count)
            { throw new InvalidDataException("PDF range is outside the input."); }
        }

        internal async ValueTask<T> ReadSyntaxAsync<T>(int offset, Func<PdfSyntax, T> parse, CancellationToken token, int? end = null)
        {
            CheckRange(offset, 1);
            int maximum = Math.Min((end ?? length) - offset, Array.MaxLength);
            int initial = Math.Min(maximum, 512);
            byte[] data = await ReadAsync(offset, initial, token).ConfigureAwait(false);
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int checkpoint = budget.ValueCheckpoint;
                try { return parse(new(data, budget, token, complete: data.Length == maximum)); }
                catch (EndOfStreamException) when (data.Length < maximum)
                {
                    budget.RestoreValues(checkpoint);
                }
                int next = (int)Math.Min(maximum, 2L * data.Length);
                int previous = data.Length;
                Array.Resize(ref data, next);
                await source.ReadRequiredAtAsync(offset + previous, data.AsMemory(previous), token).ConfigureAwait(false);
            }
        }
    }
}
