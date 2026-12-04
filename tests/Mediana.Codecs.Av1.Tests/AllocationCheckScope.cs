// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1.Tests
{
    internal readonly struct AllocationCheckScope : IDisposable
    {
        public AllocationCheckScope(long reservedBytes)
        {
            if (!GC.TryStartNoGCRegion(reservedBytes))
            {
                throw new InvalidOperationException("The AV1 allocation interval could not be established.");
            }
        }

        public static void VerifyCounter()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            byte[] control = new byte[37];
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            GC.KeepAlive(control);
            int expected = IntPtr.Size == 8 ? 64 : 52;
            if (allocated != expected)
            {
                throw new InvalidDataException($"The AV1 allocation control expected {expected} bytes but recorded {allocated}.");
            }
        }

        public void Dispose() => GC.EndNoGCRegion();
    }
}
