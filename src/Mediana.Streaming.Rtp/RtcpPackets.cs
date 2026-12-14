// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    public static class RtcpPackets
    {
        /// <summary>Finds a BYE for the specified RTP source in an RTCP datagram.</summary>
        public static bool ContainsGoodbye(ReadOnlySpan<byte> data, uint source)
        {
            while (data.Length >= 4)
            {
                int bytes = (BinaryPrimitives.ReadUInt16BigEndian(data[2..]) + 1) * 4;
                if ((data[0] >> 6) != 2 || bytes > data.Length)
                {
                    return false;
                }
                int sources = data[0] & 31;
                if (data[1] == 203 && 4 + sources * 4 <= bytes)
                {
                    for (int i = 0; i < sources; i++)
                    {
                        if (BinaryPrimitives.ReadUInt32BigEndian(data[(4 + i * 4)..]) == source)
                        {
                            return true;
                        }
                    }
                }
                data = data[bytes..];
            }
            return false;
        }
    }
}
