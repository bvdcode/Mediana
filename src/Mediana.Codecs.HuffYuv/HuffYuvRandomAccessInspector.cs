// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.HuffYuv
{
    internal class HuffYuvRandomAccessInspector(int streamIndex) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different HuffYUV stream.", nameof(packet));
            }
            return IsCompleteWordPacket(packet.Data.Length);
        }

        internal static bool IsCompleteWordPacket(int length) => length >= sizeof(uint) && length % sizeof(uint) == 0;
    }
}
