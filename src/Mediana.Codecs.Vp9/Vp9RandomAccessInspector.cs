// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vp9
{
    internal class Vp9RandomAccessInspector(int streamIndex, bool hasAlpha) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet); cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex) { throw new ArgumentException("The packet belongs to a different VP9 stream.", nameof(packet)); }
            if (!StartsWithKeyFrame(packet.Data.Span))
            {
                return false;
            }
            return !hasAlpha || (packet.TryGetSideData(EncodedAlphaPlane.Kind, out MediaPacketSideDataView alpha) &&
                StartsWithKeyFrame(alpha.Data.Span));
        }

        private static bool StartsWithKeyFrame(ReadOnlySpan<byte> accessUnit)
        {
            Span<Range> ranges = stackalloc Range[8];
            Vp9Superframe.Parse(accessUnit, ranges);
            ReadOnlySpan<byte> first = accessUnit[ranges[0]];
            Vp9FramePrefix.Read(first, out bool keyFrame);
            return keyFrame && Vp9FrameHeader.Parse(first, new()).KeyFrame;
        }
    }
}
