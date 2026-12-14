// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;

namespace Mediana.Streaming.Rtp
{
    internal abstract class RtpNalDepacketizer(EncodedStreamInfo stream, MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private static ReadOnlySpan<byte> StartCode => [0, 0, 0, 1];
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private MediaPacket? pending;
        private MediaTimestamp? unitTime;
        private int fragmentHeader;
        private int fragmentBodyStart;
        private bool hasVcl;
        private bool randomAccess;
        private bool damaged;
        private bool needsRandomAccess = true;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (pending is not null)
            {
                throw new InvalidOperationException("Read the previous RTP access unit before pushing another.");
            }

            bool newUnit = unitTime != timestamp;
            if (newUnit)
            {
                needsRandomAccess |= damaged || assembly.Length != 0;
                ResetUnit();
                unitTime = timestamp;
            }
            if (missingPackets != 0)
            {
                needsRandomAccess = true;
                damaged |= !newUnit;
            }

            if (!damaged)
            {
                bool complete = false;
                try
                {
                    ReadPayload(packet.Payload.Span);
                    complete = true;
                }
                finally
                {
                    damaged |= !complete;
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

        protected abstract void ReadPayload(ReadOnlySpan<byte> data);

        protected static ReadOnlySpan<byte> ReadAggregationUnit(ref ReadOnlySpan<byte> data)
        {
            if (data.Length < 2)
            {
                throw new InvalidDataException("The RTP aggregation length is truncated.");
            }
            int size = BinaryPrimitives.ReadUInt16BigEndian(data);
            data = data[2..];
            if (size == 0 || size > data.Length)
            {
                throw new InvalidDataException("The RTP aggregation contains an invalid NAL length.");
            }
            ReadOnlySpan<byte> unit = data[..size];
            data = data[size..];
            return unit;
        }

        // The leading bit is one for AVC first_mb_in_slice = ue(0) and HEVC first_slice_segment_in_pic_flag.
        private static bool StartsPicture(ReadOnlySpan<byte> body) => !body.IsEmpty && (body[0] & 0x80) != 0;

        protected void AppendNal(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body, bool isVcl, bool randomAccessType)
        {
            if (fragmentHeader != 0)
            {
                damaged = true;
                return;
            }
            Span<byte> target = assembly.Reserve(checked(StartCode.Length + header.Length + body.Length));
            StartCode.CopyTo(target);
            header.CopyTo(target[StartCode.Length..]);
            body.CopyTo(target[(StartCode.Length + header.Length)..]);
            hasVcl |= isVcl;
            randomAccess |= randomAccessType && StartsPicture(body);
        }

        protected void AppendFragment(ReadOnlySpan<byte> header, ReadOnlySpan<byte> body, bool start, bool end,
            bool isVcl, bool randomAccessType)
        {
            int identity = header.Length == 1 ? header[0] : BinaryPrimitives.ReadUInt16BigEndian(header);
            if (start && fragmentHeader == 0)
            {
                AppendNal(header, body, isVcl, randomAccessType: false);
                fragmentBodyStart = assembly.Length - body.Length;
                fragmentHeader = identity;
                return;
            }
            else if (start || fragmentHeader != identity)
            {
                damaged = true;
                return;
            }
            assembly.Append(body);
            if (end)
            {
                // RFC 6184 permits empty FU-A payloads, including at the start of a NAL unit.
                randomAccess |= randomAccessType && StartsPicture(assembly.Data[fragmentBodyStart..]);
                fragmentHeader = 0;
            }
        }

        private void FinishUnit(MediaTimestamp timestamp)
        {
            if (damaged || fragmentHeader != 0)
            {
                needsRandomAccess = true;
            }
            else if (assembly.Length != 0 && (!needsRandomAccess || randomAccess || !hasVcl))
            {
                int length = assembly.Length;
                using WritableMediaBuffer payload = assembly.Detach();
                pending = new(Stream.StreamIndex, payload, length, timestamp, isKeyFrame: randomAccess);
                if (randomAccess)
                {
                    needsRandomAccess = false;
                }
            }
            ResetUnit();
        }

        private void ResetUnit()
        {
            damaged = hasVcl = randomAccess = false;
            fragmentHeader = 0;
            unitTime = null;
            assembly.Clear();
        }

        public void CompleteInput() => assembly.Dispose();

        public void Dispose()
        {
            pending?.Dispose();
            assembly.Dispose();
            pending = null;
            GC.SuppressFinalize(this);
        }
    }
}
