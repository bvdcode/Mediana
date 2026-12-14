// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.UtVideo
{
    internal class UtVideoRandomAccessInspector(int streamIndex, int minimumBytes) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different Ut Video stream.", nameof(packet));
            }
            int size = packet.Data.Length;
            return size >= minimumBytes && size % sizeof(uint) == 0;
        }
    }
}
