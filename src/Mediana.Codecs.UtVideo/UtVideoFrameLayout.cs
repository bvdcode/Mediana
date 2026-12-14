// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Codecs.Entropy;
using Mediana.Formats.Video;

namespace Mediana.Codecs.UtVideo
{
    internal static class UtVideoFrameLayout
    {
        internal static UtVideoPrediction Read(ReadOnlySpan<byte> packet, int bands, Span<int> planeEnds)
        {
            int position = 0;
            int headerBytes = ByteHuffmanTable.SymbolCount + bands * sizeof(uint);
            for (int plane = 0; plane < planeEnds.Length; plane++)
            {
                int available = packet.Length - position - UtVideoConfiguration.FrameInfoSize;
                if (available < headerBytes)
                {
                    throw new InvalidDataException("The Ut Video plane header is incomplete.");
                }
                ReadOnlySpan<byte> offsets = packet.Slice(position + ByteHuffmanTable.SymbolCount, bands * sizeof(uint));
                uint end = 0;
                for (int band = 0; band < bands; band++)
                {
                    uint next = BinaryPrimitives.ReadUInt32LittleEndian(offsets[(band * sizeof(uint))..]);
                    if (next < end || next > (uint)(available - headerBytes) || next % sizeof(uint) != 0)
                    {
                        throw new InvalidDataException("An Ut Video band lies outside its plane or violates word alignment.");
                    }
                    end = next;
                }
                position += headerBytes + (int)end;
                planeEnds[plane] = position;
            }
            if (packet.Length - position != UtVideoConfiguration.FrameInfoSize)
            {
                throw new InvalidDataException("The Ut Video frame information is misplaced.");
            }
            uint info = BinaryPrimitives.ReadUInt32LittleEndian(packet[position..]);
            if ((info & ~0x300u) != 0)
            {
                throw new NotSupportedException("The Ut Video frame uses unknown flags.");
            }
            return (UtVideoPrediction)(info >> 8);
        }

        internal static int MinimumPacketBytes(int planeCount, int bands) =>
            planeCount * (ByteHuffmanTable.SymbolCount + bands * sizeof(uint)) + UtVideoConfiguration.FrameInfoSize;
    }
}
