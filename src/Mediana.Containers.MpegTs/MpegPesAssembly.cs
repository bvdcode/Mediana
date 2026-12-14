// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Containers.MpegTs
{
    internal class MpegPesAssembly(long start, bool randomAccess)
    {
        private readonly List<MpegPayloadRange> ranges = [];
        private readonly byte[] header = new byte[MpegPesHeader.MaximumHeaderLength];
        private int headerBytes;
        private int received;

        public bool IsComplete
        {
            get
            {
                int length = headerBytes >= 6 ? BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4)) : 0;
                return length != 0 && received >= length + 6;
            }
        }

        public long Position { get; } = start;

        public void Add(long offset, ReadOnlySpan<byte> payload)
        {
            ranges.Add(new(offset, payload.Length));
            received = checked(received + payload.Length);
            int copied = Math.Min(header.Length - headerBytes, payload.Length);
            payload[..copied].CopyTo(header.AsSpan(headerBytes));
            headerBytes += copied;
        }

        public MpegSystemsPacket? Finish(MpegSystemsTrack track) =>
            track.Add(Position, ranges, MpegPesHeader.Read(header.AsSpan(0, headerBytes)), randomAccess ? true : null);
    }
}
