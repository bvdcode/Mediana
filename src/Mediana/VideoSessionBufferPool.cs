// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana
{
    /// <summary>Reuses exact-size video storage within the session budget.</summary>
    internal class VideoSessionBufferPool(long budget) : ArrayPool<byte>, IDisposable
    {
        private const int IdleSlots = 16;
        private readonly Lock gate = new();
        private readonly List<byte[]> idle = new(IdleSlots);
        private long liveBytes;
        private long idleBytes;
        private long peakLiveBytes;
        private bool closed;

        public override byte[] Rent(int minimumLength)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(closed, this);
                long nextLive = liveBytes + minimumLength;
                peakLiveBytes = Math.Max(peakLiveBytes, nextLive);
                for (int index = idle.Count - 1; index >= 0; index--)
                {
                    if (idle[index].Length == minimumLength)
                    {
                        liveBytes = nextLive;
                        return Remove(index);
                    }
                }

                // Evict idle storage before a larger request consumes the remaining budget.
                while (idle.Count > 0 && idleBytes + nextLive > budget)
                {
                    Remove(0);
                }
                byte[] array = GC.AllocateUninitializedArray<byte>(minimumLength);
                liveBytes = nextLive;
                return array;
            }
        }

        public override void Return(byte[] array, bool clearArray = false)
        {
            lock (gate)
            {
                liveBytes -= array.Length;
                if (closed)
                {
                    return;
                }
                if (clearArray)
                {
                    Array.Clear(array);
                }
                // Keep a working set across layout changes without retaining an entire stream.
                while (idle.Count == IdleSlots || idleBytes + array.Length > peakLiveBytes)
                {
                    Remove(0);
                }
                idle.Add(array);
                idleBytes += array.Length;
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                closed = true;
                idle.Clear();
                idleBytes = 0;
            }
            GC.SuppressFinalize(this);
        }

        private byte[] Remove(int index)
        {
            byte[] array = idle[index];
            idle.RemoveAt(index);
            idleBytes -= array.Length;
            return array;
        }
    }
}
