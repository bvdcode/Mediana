// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    internal readonly record struct RtpJpegFrameHeader(int Width, int Height, byte Sampling, byte Quality, ushort RestartInterval)
    {
        private const int HeaderLength = 8;
        private const int RestartLength = 4;
        internal const int MaximumScanLength = 1 << 24;
        internal const int MaximumDimension = byte.MaxValue * 8;

        internal int Length => RestartInterval == 0 ? HeaderLength : HeaderLength + RestartLength;

        internal void Write(Span<byte> target, int offset)
        {
            BinaryPrimitives.WriteUInt32BigEndian(target, (uint)offset);
            target[4] = (byte)(Sampling - 0x21);
            target[5] = Quality;
            target[6] = (byte)((Width + 7) / 8);
            target[7] = (byte)((Height + 7) / 8);
            if (RestartInterval != 0)
            {
                target[4] |= 64;
                BinaryPrimitives.WriteUInt16BigEndian(target[HeaderLength..], RestartInterval);
                // RFC 2435 section 3.1.7, fragments need not align with restart intervals.
                BinaryPrimitives.WriteUInt16BigEndian(target[(HeaderLength + 2)..], ushort.MaxValue);
            }
        }

        public static RtpJpegFrameHeader Read(ReadOnlySpan<byte> data, out int fragmentOffset, out int headerBytes)
        {
            if (data.Length < HeaderLength)
            {
                throw new InvalidDataException("The RTP/JPEG header is truncated.");
            }
            if (data[0] != 0 || data[4] is not (0 or 1 or 64 or 65))
            {
                throw new NotSupportedException("Only progressive RTP/JPEG types 0, 1, 64 and 65 are supported.");
            }
            fragmentOffset = (data[1] << 16) | (data[2] << 8) | data[3];
            byte quality = data[5];
            int width = data[6] * 8;
            int height = data[7] * 8;
            if (quality is 0 or >= 100 and < 128)
            {
                throw new InvalidDataException("The RTP/JPEG quality value is reserved.");
            }
            ushort interval = 0;
            headerBytes = HeaderLength;
            if (data[4] >= 64)
            {
                headerBytes += RestartLength;
                if (data.Length < headerBytes)
                {
                    throw new InvalidDataException("The RTP/JPEG restart header is truncated.");
                }
                interval = BinaryPrimitives.ReadUInt16BigEndian(data[HeaderLength..]);
                if (interval == 0)
                {
                    throw new InvalidDataException("The RTP/JPEG restart interval is zero.");
                }
            }
            return new(width, height, (byte)((data[4] & 1) == 0 ? 0x21 : 0x22), quality, interval);
        }
    }
}
