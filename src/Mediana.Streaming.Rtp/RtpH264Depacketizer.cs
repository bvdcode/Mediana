// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal class RtpH264Depacketizer(EncodedStreamInfo stream, bool fragmentedMode, MediaBufferAllocator allocator)
        : IRtpDepacketizer
    {
        private static ReadOnlySpan<byte> StartCode => [0, 0, 0, 1];
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private MediaPacket? pending;
        private MediaTimestamp? unitTime;
        private int fragmentHeader;
        private bool hasVcl;
        private bool isIdr;
        private bool damaged;
        private bool needsIdr = true;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous H.264 RTP access unit before pushing another.");
            }

            bool newUnit = unitTime != timestamp;
            if (newUnit)
            {
                if (unitTime is not null && assembly.Length != 0)
                {
                    needsIdr = true;
                }
                ResetUnit();
                unitTime = timestamp;
            }
            if (missingPackets != 0)
            {
                needsIdr = true;
                damaged |= !newUnit;
            }

            ReadOnlySpan<byte> data = packet.Payload.Span;
            if (!damaged && !data.IsEmpty)
            {
                int type = H264Nal.Type(data);
                if (fragmentHeader != 0 && type != 28)
                {
                    damaged = true;
                }
                else if (type <= 23)
                {
                    AppendNal(data, type);
                }
                else if (type == 24 && fragmentedMode)
                {
                    ReadAggregation(data[1..]);
                }
                else if (type == 28 && fragmentedMode)
                {
                    ReadFragment(data);
                }
                else
                {
                    throw new InvalidDataException("The H.264 RTP packet does not match its packetization mode.");
                }
            }

            if (packet.Marker)
            {
                FinishUnit(timestamp);
            }
        }

        public MediaPacket? Read()
        {
            MediaPacket? packet = pending;
            pending = null;
            return packet;
        }

        private void ReadAggregation(ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                if (data.Length < 2)
                {
                    throw new InvalidDataException("The H.264 RTP aggregation length is truncated.");
                }
                int size = BinaryPrimitives.ReadUInt16BigEndian(data);
                data = data[2..];
                if (size == 0 || size > data.Length)
                {
                    throw new InvalidDataException("The H.264 RTP aggregation contains an invalid NAL length.");
                }
                int type = H264Nal.Type(data[..size]);
                if (type > 23)
                {
                    throw new InvalidDataException("An H.264 RTP aggregation cannot contain another packetization header.");
                }
                AppendNal(data[..size], type);
                data = data[size..];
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
            int header = (data[0] & 0xe0) | type;
            if (type is 0 or > 23 || (start && end))
            {
                throw new InvalidDataException("The H.264 RTP fragment header is invalid.");
            }
            if (start && fragmentHeader == 0)
            {
                Span<byte> nal = stackalloc byte[1] { (byte)header };
                AppendNal(nal, type);
                fragmentHeader = header;
            }
            else if (start || fragmentHeader != header)
            {
                damaged = true;
                return;
            }
            assembly.Append(data[2..]);
            if (end)
            {
                fragmentHeader = 0;
            }
        }

        private void AppendNal(ReadOnlySpan<byte> data, int type)
        {
            assembly.Append(StartCode);
            assembly.Append(data);
            hasVcl |= type is >= 1 and <= 5;
            isIdr |= type == 5;
        }

        private void FinishUnit(MediaTimestamp timestamp)
        {
            if (damaged || fragmentHeader != 0)
            {
                needsIdr = true;
            }
            else if (assembly.Length != 0 && (!needsIdr || isIdr || !hasVcl))
            {
                int length = assembly.Length;
                using WritableMediaBuffer payload = assembly.Detach();
                pending = new(stream.StreamIndex, payload, length, timestamp, isKeyFrame: isIdr);
                if (isIdr)
                {
                    needsIdr = false;
                }
            }
            ResetUnit();
            unitTime = null;
        }

        private void ResetUnit()
        {
            damaged = hasVcl = isIdr = false;
            fragmentHeader = 0;
            assembly.Clear();
        }

        public void Dispose()
        {
            pending?.Dispose();
            assembly.Dispose();
            pending = null;
            GC.SuppressFinalize(this);
        }
    }
}
