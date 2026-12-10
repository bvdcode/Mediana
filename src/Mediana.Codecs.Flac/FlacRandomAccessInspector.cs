// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Flac
{
    internal class FlacRandomAccessInspector(int streamIndex, FlacConfiguration configuration, bool framed) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different FLAC stream.", nameof(packet));
            }
            return framed && FlacFrameHeader.TryRead(packet.Data.Span, configuration, out FlacFrameHeader frame) &&
                packet.Data.Length - frame.ByteLength >= 3;
        }
    }
}
