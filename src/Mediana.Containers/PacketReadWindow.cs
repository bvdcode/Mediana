// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Containers
{
    internal static class PacketReadWindow
    {
        internal static int Measure<T>(PagedIndex<T> packets, long index, long start, int prefixLength,
            int capacity, Func<T, long> prefixEnd, CancellationToken token) where T : unmanaged
        {
            long end = checked(start + prefixLength);
            for (long next = index + 1; next < packets.Count; next++)
            {
                token.ThrowIfCancellationRequested();
                long candidate = prefixEnd(packets[next]);
                if (candidate <= end || candidate - start > capacity)
                {
                    break;
                }
                end = candidate;
            }
            return (int)(end - start);
        }
    }
}
