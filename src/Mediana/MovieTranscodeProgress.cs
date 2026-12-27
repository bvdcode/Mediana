// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana
{
    internal class MovieTranscodeProgress
    {
        private readonly int videoStreamIndex;
        private readonly CountingWriteStream output;
        private readonly MediaDuration? total;
        private readonly Action<MediaOutputProgress> report;
        private readonly MediaDurationAccumulator processed = new();

        internal MovieTranscodeProgress(int videoStreamIndex, CountingWriteStream output, MediaDuration? total,
            Action<MediaOutputProgress> report)
        {
            this.videoStreamIndex = videoStreamIndex;
            this.output = output;
            this.total = total;
            this.report = report;
        }

        internal void Observe(MediaPacket packet)
        {
            if (packet.StreamIndex == videoStreamIndex)
            {
                processed.Add(packet.Duration);
            }
            report(new(processed.Duration, output.BytesWritten, false, total));
        }

        internal void Complete()
        {
            report(new(processed.Duration, output.BytesWritten, true, total));
        }
    }
}
