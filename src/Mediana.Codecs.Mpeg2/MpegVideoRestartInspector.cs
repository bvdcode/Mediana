// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.Mpeg2
{
    internal class MpegVideoRestartInspector(int streamIndex, bool mpeg1) : IRandomAccessInspector
    {
        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                return false;
            }
            Mpeg2Sequence? sequence = null;
            Mpeg2StartCodes units = new(packet.Data.Span);
            while (units.TryRead(out byte code, out ReadOnlySpan<byte> payload))
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (code)
                {
                    case 0xb3:
                        sequence = Mpeg2Sequence.Read(payload, mpeg1);
                        break;
                    case 0xb5 when !mpeg1 && sequence is not null && !payload.IsEmpty && (payload[0] >> 4) == 1:
                        Mpeg2BitReader bits = new(payload);
                        bits.Skip(4);
                        sequence.ReadExtension(ref bits);
                        break;
                    case 0:
                        return sequence is not null && (mpeg1 || sequence.Extended)
                            && Mpeg2PictureHeader.Read(payload, mpeg1).Kind == Mpeg2PictureKind.Intra;
                }
            }
            return false;
        }
    }
}
