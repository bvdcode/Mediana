// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.H264
{
    internal class H264TemporalQuantizationFrame(Memory<byte> storage, int blocks)
    {
        public int Appearance { get; set; }
        public int PreviousAppearance { get; set; }
        public MediaTimestamp? PreviousTimestamp { get; set; }
        public VideoFrame? Frame { get; set; }
        public Span<byte> Samples => storage.Span[..(16 * blocks)];
        public Span<ushort> IntraCost => MemoryMarshal.Cast<byte, ushort>(storage.Span.Slice(16 * blocks, 2 * blocks));
        public Span<byte> PredictionGain => storage.Span.Slice(18 * blocks, blocks);
    }
}
