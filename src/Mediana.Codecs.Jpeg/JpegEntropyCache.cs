// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Codecs.Jpeg
{
    internal class JpegEntropyCache(MediaBufferAllocator allocator, bool monochrome) : IDisposable
    {
        private const int TableSize = 256;
        private const int MaximumTables = 4;
        private const int ReplayCount = 512;
        private readonly MediaBufferBuilder tokens = new(allocator);
        private readonly uint[] staging = new uint[1024];
        private readonly int[] histogram = new int[MaximumTables * TableSize];
        private readonly int[] symbolCounts = new int[MaximumTables];
        private readonly byte[] counts = new byte[MaximumTables * JpegHuffmanOptimizer.MaximumLength];
        private readonly byte[] symbols = new byte[MaximumTables * TableSize];
        private readonly uint[] codes = new uint[MaximumTables * TableSize];
        private int staged;
        private int replayed;

        internal void Reset()
        {
            tokens.Clear();
            Array.Clear(histogram);
            staged = 0;
            replayed = 0;
        }

        internal void Record(int slot, int symbol, uint amplitude)
        {
            int index = slot * TableSize + symbol;
            histogram[index]++;
            staging[staged++] = ((uint)index << 16) | amplitude;
            if (staged == staging.Length) { Flush(); }
        }

        internal void BuildTables()
        {
            Flush();
            int tables = monochrome ? 2 : MaximumTables;
            for (int table = 0; table < tables; table++)
            {
                int offset = table * TableSize;
                Span<byte> lengths = counts.AsSpan(table * JpegHuffmanOptimizer.MaximumLength, JpegHuffmanOptimizer.MaximumLength);
                Span<byte> values = symbols.AsSpan(offset, TableSize);
                int count = JpegHuffmanOptimizer.Build(histogram.AsSpan(offset, TableSize), lengths, values);
                symbolCounts[table] = count;
                JpegEncodingTables.WriteCodes(lengths, values[..count], codes.AsSpan(offset, TableSize));
            }
        }

        internal ReadOnlySpan<byte> Counts(int table)
            => counts.AsSpan(table * JpegHuffmanOptimizer.MaximumLength, JpegHuffmanOptimizer.MaximumLength);

        internal ReadOnlySpan<byte> Symbols(int table) => symbols.AsSpan(table * TableSize, symbolCounts[table]);

        internal bool Replay(JpegOutput output, CancellationToken token)
        {
            ReadOnlySpan<uint> scan = MemoryMarshal.Cast<byte, uint>(tokens.Memory.Span);
            while (replayed < scan.Length && output.CanWriteMcu)
            {
                token.ThrowIfCancellationRequested();
                int length = Math.Min(scan.Length - replayed, ReplayCount);
                foreach (uint item in scan.Slice(replayed, length))
                {
                    int index = (int)(item >> 16);
                    int amplitudeLength = (index & TableSize) == 0 ? index & 255 : index & 15;
                    output.WriteSymbol(codes[index], item & 65535, amplitudeLength);
                }
                replayed += length;
            }
            return replayed == scan.Length;
        }

        private void Flush()
        {
            if (staged == 0) { return; }
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(staging.AsSpan(0, staged));
            bytes.CopyTo(tokens.Append(bytes.Length, bytes.Length));
            staged = 0;
        }

        public void Dispose()
        {
            tokens.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
