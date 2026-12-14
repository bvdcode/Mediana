// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana
{
    /// <summary>Single producer, one consumer. A waiting consumer never reserves an old frame.</summary>
    internal class LiveFrameQueue<T> : IDisposable where T : class, IDisposable
    {
        private readonly Lock gate = new();
        private Queue<(T Frame, int Units)> frames = [];
        private TaskCompletionSource? ready;
        private int rate;
        private long units;
        private long decoded;
        private long dropped;
        private long taken;
        private bool finished;
        private bool unavailable;

        public long Decoded => Interlocked.Read(ref decoded);
        public long Dropped => Interlocked.Read(ref dropped);
        public long Taken => Interlocked.Read(ref taken);

        public void Publish(T frame, int size, int sampleRate, Int128 capacity)
        {
            T? expired = null;
            List<T>? batch = null;
            lock (gate)
            {
                frames.Enqueue((frame, size));
                units += size;
                while (frames.Count > 1 && (sampleRate != rate || units > capacity))
                {
                    Interlocked.Increment(ref dropped);
                    if (expired is null) { expired = Remove(); }
                    else { (batch ??= [expired]).Add(Remove()); }
                }
                rate = sampleRate;
                Interlocked.Increment(ref decoded);
                WakeReader();
            }
            if (batch is not null) { MediaResourceCleanup.DisposeAll(batch); }
            else { expired?.Dispose(); }
        }

        public T? Take()
        {
            lock (gate) { return TakeCore(); }
        }

        public async ValueTask<T?> ReadAsync(Task completion, CancellationToken token)
        {
            while (true)
            {
                Task wait;
                lock (gate)
                {
                    token.ThrowIfCancellationRequested();
                    if (TakeCore() is T frame) { return frame; }
                    if (finished) { break; }
                    if (unavailable) { return null; }
                    ready ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
                    wait = ready.Task;
                }
                await wait.WaitAsync(token).ConfigureAwait(false);
            }
            await completion.ConfigureAwait(false);
            return null;
        }

        public void SetAvailable(bool available)
        {
            lock (gate)
            {
                unavailable = !available;
                if (unavailable) { WakeReader(); }
            }
        }

        public void Finish()
        {
            lock (gate)
            {
                finished = true;
                WakeReader();
            }
        }

        private T? TakeCore()
        {
            if (frames.Count == 0) { return null; }
            Interlocked.Increment(ref taken);
            return Remove();
        }

        private T Remove()
        {
            (T frame, int size) = frames.Dequeue();
            units -= size;
            return frame;
        }

        private void WakeReader()
        {
            ready?.TrySetResult();
            ready = null;
        }

        public void DiscardPending()
        {
            Queue<(T Frame, int Units)> pending;
            lock (gate)
            {
                pending = frames;
                Interlocked.Add(ref dropped, pending.Count);
                frames = [];
                units = 0;
            }
            MediaResourceCleanup.DisposeAll(pending.Select(item => item.Frame));
        }

        public void Dispose()
        {
            DiscardPending();
            GC.SuppressFinalize(this);
        }
    }
}
