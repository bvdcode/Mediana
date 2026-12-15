// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    internal readonly struct MatroskaQueuedBlock : IDisposable
    {
        private readonly MediaBuffer data;
        private readonly MediaPacketSideData? alpha;

        public MatroskaQueuedBlock(MatroskaMuxFrame frame, MediaPacket packet)
        {
            Frame = frame;
            data = packet.RetainData();
            bool retained = false;
            try
            {
                alpha = frame.AlphaIndex >= 0 ? packet.RetainSideData(frame.AlphaIndex) : null;
                retained = true;
            }
            finally
            {
                if (!retained) { data.Dispose(); }
            }
        }

        public MatroskaMuxFrame Frame { get; }
        public ReadOnlyMemory<byte> Data => data.Memory;
        public ReadOnlyMemory<byte> Alpha => alpha?.Data ?? default;

        public void Dispose()
        {
            try { data.Dispose(); }
            finally { alpha?.Dispose(); }
        }
    }
}
