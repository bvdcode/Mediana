// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mediana.Core.Memory;

namespace Mediana.Containers
{
    internal class PagedIndex<T>(MediaBufferAllocator allocator) : IDisposable where T : unmanaged
    {
        private const int EntriesPerPage = 256;
        private static readonly int EntryBytes = Unsafe.SizeOf<T>();
        private readonly List<WritableMediaBuffer> pages = [];
        public long Count { get; private set; }

        public T this[long index]
        {
            get
            {
                ArgumentOutOfRangeException.ThrowIfNegative(index);
                ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
                return MemoryMarshal.Read<T>(pages[checked((int)(index / EntriesPerPage))].Span
                    .Slice((int)(index % EntriesPerPage) * EntryBytes, EntryBytes));
            }
        }

        public void Replace(long index, T entry)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            MemoryMarshal.Write(pages[checked((int)(index / EntriesPerPage))].Span
                .Slice((int)(index % EntriesPerPage) * EntryBytes, EntryBytes), in entry);
        }

        public void Add(T entry)
        {
            if (Count % EntriesPerPage == 0)
            {
                WritableMediaBuffer page = allocator.Allocate(EntryBytes * EntriesPerPage);
                bool added = false;
                try { pages.Add(page); added = true; }
                finally { if (!added) { page.Dispose(); } }
            }
            MemoryMarshal.Write(pages[checked((int)(Count / EntriesPerPage))].Span
                .Slice((int)(Count % EntriesPerPage) * EntryBytes, EntryBytes), in entry);
            Count = checked(Count + 1);
        }

        public void Dispose()
        {
            foreach (WritableMediaBuffer page in pages) { page.Dispose(); }
            pages.Clear();
            Count = 0;
        }
    }
}
