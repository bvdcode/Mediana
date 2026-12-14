// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal class RtpH264Depacketizer(EncodedStreamInfo stream, bool fragmentedMode, MediaBufferAllocator allocator)
        : RtpNalDepacketizer(stream, allocator)
    {
        protected override void ReadPayload(ReadOnlySpan<byte> data)
        {
            if (data.IsEmpty)
            {
                return;
            }
            int type = H264Nal.Type(data);
            switch (type)
            {
                case <= 23:
                    AppendNal(data[..1], data[1..], type <= 5, type == 5);
                    break;
                case 24 when fragmentedMode:
                    data = data[1..];
                    while (!data.IsEmpty)
                    {
                        ReadOnlySpan<byte> unit = ReadAggregationUnit(ref data);
                        int inner = H264Nal.Type(unit);
                        if (inner > 23)
                        {
                            throw new InvalidDataException("An H.264 RTP aggregation cannot contain another packetization header.");
                        }
                        AppendNal(unit[..1], unit[1..], inner <= 5, inner == 5);
                    }
                    break;
                case 28 when fragmentedMode:
                    ReadFragment(data);
                    break;
                default:
                    throw new InvalidDataException("The H.264 RTP packet does not match its packetization mode.");
            }
        }

        private void ReadFragment(ReadOnlySpan<byte> data)
        {
            if (data.Length < 2)
            {
                throw new InvalidDataException("The H.264 RTP fragment header is truncated.");
            }
            int type = data[1] & 31;
            bool start = (data[1] & 128) != 0;
            bool end = (data[1] & 64) != 0;
            if (type is 0 or > 23 || (start && end))
            {
                throw new InvalidDataException("The H.264 RTP fragment header is invalid.");
            }
            byte header = (byte)((data[0] & 0xe0) | type);
            AppendFragment([header], data[2..], start, end, type <= 5, type == 5);
        }
    }
}
