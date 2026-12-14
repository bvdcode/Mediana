// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal class RtpHevcDepacketizer(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        : RtpNalDepacketizer(stream, allocator)
    {
        protected override void ReadPayload(ReadOnlySpan<byte> data)
        {
            HevcNalHeader header = HevcNalHeader.Read(data);
            ReadOnlySpan<byte> body = data[HevcNalHeader.Length..];
            int type = header.Type;
            if (type == 50)
            {
                if (body.Length < 2 || (body[0] & 128) != 0)
                {
                    throw new InvalidDataException("The HEVC PACI header is invalid.");
                }
                type = (body[0] >> 1) & 63;
                int extension = ((body[0] & 1) << 4) | (body[1] >> 4);
                if (extension > body.Length - 2 || ((body[1] & 8) != 0 && extension < 3))
                {
                    throw new InvalidDataException("The HEVC PACI extension is truncated.");
                }
                body = body[(2 + extension)..];
            }

            switch (type)
            {
                case 48:
                    ReadAggregation(body);
                    break;
                case 49:
                    ReadFragment(data, body, header.IsBaseLayer);
                    break;
                case < 48:
                    AppendUnit([(byte)((type << 1) | (data[0] & 1)), data[1]], body, type, header.IsBaseLayer);
                    break;
                default:
                    throw new InvalidDataException("Invalid HEVC RTP payload type.");
            }
        }

        private void ReadAggregation(ReadOnlySpan<byte> data)
        {
            int count = 0;
            while (!data.IsEmpty)
            {
                ReadOnlySpan<byte> unit = ReadAggregationUnit(ref data);
                HevcNalHeader header = HevcNalHeader.Read(unit);
                if (header.Type >= 48)
                {
                    throw new InvalidDataException("An HEVC aggregation cannot contain packetization headers.");
                }
                AppendUnit(unit[..HevcNalHeader.Length], unit[HevcNalHeader.Length..], header.Type, header.IsBaseLayer);
                count++;
            }
            if (count < 2)
            {
                throw new InvalidDataException("An HEVC aggregation must contain at least two NAL units.");
            }
        }

        private void AppendUnit(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body, int type, bool baseLayer)
        {
            if (body.IsEmpty && type is not (36 or 37))
            {
                throw new InvalidDataException("The HEVC RTP NAL unit is empty.");
            }
            AppendNal(header, type < 32, baseLayer && type is >= 16 and <= 21 && (body[0] & 128) != 0, body);
        }

        private void ReadFragment(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> body, bool baseLayer)
        {
            if (body.Length < 2)
            {
                throw new InvalidDataException("The HEVC RTP fragment is truncated.");
            }
            int type = body[0] & 63;
            bool start = (body[0] & 128) != 0;
            bool end = (body[0] & 64) != 0;
            if (type >= 48 || (start && end))
            {
                throw new InvalidDataException("The HEVC RTP fragment header is invalid.");
            }
            byte first = (byte)((type << 1) | (payload[0] & 1));
            bool randomAccess = baseLayer && type is >= 16 and <= 21 && (body[1] & 128) != 0;
            AppendFragment([first, payload[1]], body[1..], start, end, type < 32, randomAccess);
        }
    }
}
