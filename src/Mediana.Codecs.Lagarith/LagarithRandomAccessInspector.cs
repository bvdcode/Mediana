// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.Lagarith
{
    internal class LagarithRandomAccessInspector(int streamIndex) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different Lagarith stream.", nameof(packet));
            }
            return !packet.Data.IsEmpty && (LagarithFrameType)packet.Data.Span[0] switch
            {
                LagarithFrameType.Gray => packet.Data.Length >= 2,
                LagarithFrameType.SolidRgb => packet.Data.Length >= 4,
                LagarithFrameType.SolidRgba => packet.Data.Length >= 5,
                LagarithFrameType.UnalignedRgb or LagarithFrameType.Rgb or LagarithFrameType.Yuy2 or LagarithFrameType.Yv12 =>
                    packet.Data.Length >= 15,
                LagarithFrameType.Rgba => packet.Data.Length >= 21,
                _ => false,
            };
        }
    }
}
