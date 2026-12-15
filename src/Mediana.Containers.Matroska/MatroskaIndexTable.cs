// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Numerics;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    /// <summary>Paged native index storage. Pages share one cumulative index budget.
    /// Operations and disposal are sequential; values contain no managed references.</summary>
    internal class MatroskaIndexTable<T>(MatroskaIndexBudget budget) : IDisposable where T : unmanaged
    {
        private const int CompactPageBytes = 4 * 1024;
        private const int LargePageBytes = 64 * 1024;
        private static readonly int EntryBytes = Unsafe.SizeOf<T>();
        private readonly int pageShift = BitOperations.Log2((uint)Math.Max(1,
            (budget.HasExplicitLimit ? CompactPageBytes : LargePageBytes) / EntryBytes));
        private readonly List<WritableMediaBuffer> pages = [];
        private int highWaterMark;
        private int usedInLastPage;
        private int lastPageCapacity;
        private bool disposed;

        public int Count { get; private set; }

        public void Rewind()
        {
            highWaterMark = Math.Max(highWaterMark, Count);
            Count = 0;
        }

        public void Add(T value)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (Count == int.MaxValue)
            {
                throw new NotSupportedException("The Matroska index table has too many entries.");
            }
            if (Count < highWaterMark)
            {
                int next = Count++;
                Entry(next) = value;
                return;
            }
            if (usedInLastPage == lastPageCapacity)
            {
                AddPage();
            }
            MemoryMarshal.Cast<byte, T>(pages[^1].Span)[usedInLastPage] = value;
            usedInLastPage++;
            Count++;
        }

        private void AddPage()
        {
            int requested = 1 << Math.Min(pages.Count, pageShift);
            int capacity = Math.Min(requested, budget.RemainingBytes / EntryBytes);
            if (capacity == 0)
            {
                throw new NotSupportedException("The Matroska packet index exceeds its configured byte limit.");
            }
            WritableMediaBuffer page = budget.Allocate(capacity * EntryBytes);
            bool stored = false;
            try
            {
                pages.Add(page);
                stored = true;
            }
            finally
            {
                if (!stored)
                {
                    page.Dispose();
                }
            }
            lastPageCapacity = capacity;
            usedInLastPage = 0;
        }

        public T Get(int index) => Entry(index);

        public void Set(int index, T value) => Entry(index) = value;

        private ref T Entry(int index)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            int prefixEntries = (2 << pageShift) - 1;
            int page;
            int offset;
            if (index < prefixEntries)
            {
                page = BitOperations.Log2((uint)index + 1);
                offset = index - ((1 << page) - 1);
            }
            else
            {
                int tail = index - prefixEntries;
                page = pageShift + 1 + (tail >> pageShift);
                offset = tail & ((1 << pageShift) - 1);
            }
            return ref MemoryMarshal.Cast<byte, T>(pages[page].Span)[offset];
        }

        public void Dispose()
        {
            disposed = true;
            foreach (WritableMediaBuffer page in pages)
            {
                page.Dispose();
            }
            pages.Clear();
            GC.SuppressFinalize(this);
        }
    }
}
