// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Timing;
using Mediana.Execution;

namespace Mediana
{
    internal class MediaInputProgress
    {
        private readonly Lock gate = new();
        private readonly MediaDurationAccumulator processed = new();
        private long frames;

        public (long Frames, MediaDuration? Duration) GetSnapshot()
        {
            lock (gate)
            {
                return (frames, processed.Duration);
            }
        }

        public void Add(MediaDuration? duration)
        {
            lock (gate)
            {
                processed.Add(duration);
                frames = checked(frames + 1);
            }
        }
    }
}
