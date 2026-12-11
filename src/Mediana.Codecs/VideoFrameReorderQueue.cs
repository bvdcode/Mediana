// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs
{
    /// <summary>Owns decoded output leases until their display order is available.</summary>
    internal class VideoFrameReorderQueue<TOrder> : IDisposable where TOrder : struct, IComparable<TOrder>
    {
        private readonly SortedDictionary<TOrder, VideoFrame?> pending = [];
        private readonly Queue<VideoFrame> ready = [];
        private TOrder? lastOrder;
        private bool disposed;
        public bool HasReady => ready.Count != 0;
        public int PendingCount => pending.Count;

        public int CountPending<TState>(TState state, Func<TOrder, TState, bool> predicate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            int count = 0;
            foreach (TOrder order in pending.Keys)
            {
                if (predicate(order, state)) { count++; }
            }
            return count;
        }

        public bool TryMakeFirstReady(out TOrder order)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (pending.Count == 0)
            {
                order = default;
                return false;
            }
            order = MoveFirst();
            return true;
        }

        public void Add(VideoFrame frame, TOrder order, int maximumReorder)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(frame);
            AddEntry(frame, order, maximumReorder);
        }

        public void AddDiscarded(TOrder order, int maximumReorder)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            AddEntry(null, order, maximumReorder);
        }

        private void AddEntry(VideoFrame? frame, TOrder order, int maximumReorder)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(maximumReorder);
            if (lastOrder is TOrder previous && order.CompareTo(previous) <= 0 || pending.ContainsKey(order))
            { throw new InvalidDataException("Video picture order is duplicated or exceeds the permitted reordering delay."); }
            pending.Add(order, frame);
            while (pending.Count > maximumReorder) { MoveFirst(); }
        }

        public void BeginSequence(bool discardPending)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (discardPending)
            {
                foreach (VideoFrame? frame in pending.Values) { frame?.Dispose(); }
                pending.Clear();
            }
            else { Drain(); }
            lastOrder = null;
        }

        public VideoFrame? Receive()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return ready.TryDequeue(out VideoFrame? frame) ? frame : null;
        }

        public void Drain()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            while (pending.Count != 0) { MoveFirst(); }
        }

        private TOrder MoveFirst()
        {
            KeyValuePair<TOrder, VideoFrame?> entry = pending.First();
            if (entry.Value is VideoFrame frame)
            {
                ready.Enqueue(frame);
            }
            pending.Remove(entry.Key);
            lastOrder = entry.Key;
            return entry.Key;
        }

        public void Dispose()
        {
            if (disposed) { return; }
            foreach (VideoFrame? frame in pending.Values) { frame?.Dispose(); }
            pending.Clear();
            while (ready.TryDequeue(out VideoFrame? frame)) { frame.Dispose(); }
            disposed = true;
        }
    }
}
