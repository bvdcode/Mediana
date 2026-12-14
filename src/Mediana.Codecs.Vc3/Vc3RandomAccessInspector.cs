// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    internal class Vc3RandomAccessInspector(int streamIndex) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to another VC-3 stream.", nameof(packet));
            }
            return packet.Data.Length > Vc3CodingUnitHeader.MinimumHeaderSize &&
                Vc3CodingUnitHeader.HasHeaderPrefix(packet.Data.Span);
        }
    }
}
