// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vp8
{
    internal class Vp8RandomAccessInspector(int streamIndex, bool hasAlpha) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex) { throw new ArgumentException("The packet belongs to a different VP8 stream.", nameof(packet)); }
            Vp8UncompressedHeader color = Vp8UncompressedHeader.Parse(packet.Data.Span);
            if (!color.KeyFrame || !hasAlpha)
            {
                return color.KeyFrame;
            }
            if (!packet.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView data))
            {
                return false;
            }
            Vp8UncompressedHeader alpha = Vp8UncompressedHeader.Parse(data.Data.Span);
            return alpha.KeyFrame && alpha.Width == color.Width && alpha.Height == color.Height &&
                (!color.ShowFrame || alpha.ShowFrame);
        }
    }
}
