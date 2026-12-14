// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    internal class RtpAacDepacketizer(EncodedStreamInfo stream, AacConfiguration configuration, RtpAacFormat format,
        MediaBufferAllocator allocator) : IRtpDepacketizer
    {
        private readonly RtpAacEmission output = new(stream, configuration, format.ConstantDuration, format.MaxDisplacement);
        private readonly RtpPayloadAssembly assembly = new(allocator);
        private MediaTimestamp? fragmentTime;
        private RtpAacAuHeader fragment;
        private bool damaged;

        public EncodedStreamInfo Stream => stream;

        public void Push(RtpPacket packet, MediaTimestamp timestamp, int missingPackets)
        {
            if (fragmentTime != timestamp)
            {
                assembly.Clear();
                fragmentTime = null;
                damaged = false;
            }
            else if (missingPackets != 0)
            {
                assembly.Clear();
                damaged = true;
            }

            RtpAacAuReader headers = new(packet.Payload.Span, format, out ReadOnlySpan<byte> body);
            if (format.HasHeaders)
            {
                ReadAccessUnits(headers, body, timestamp, packet.Marker);
            }
            else if (format.ConstantSize != 0 && body.Length != 0 && body.Length % format.ConstantSize == 0 && fragmentTime is null)
            {
                using MediaBuffer data = Copy(body);
                for (int offset = 0; offset < body.Length; offset += format.ConstantSize)
                {
                    Emit(data, offset, format.ConstantSize, timestamp, offset / format.ConstantSize, default);
                }
            }
            else
            {
                int size = format.ConstantSize == 0 && packet.Marker && fragmentTime is null ? body.Length : format.ConstantSize;
                AcceptFragment(body, timestamp, new(size, 0, null, 0, null), packet.Marker);
            }
        }

        private void ReadAccessUnits(RtpAacAuReader headers, ReadOnlySpan<byte> body, MediaTimestamp timestamp, bool marker)
        {
            RtpAacAuReader scan = headers;
            if (!scan.TryRead(out RtpAacAuHeader first))
            {
                throw new InvalidDataException("The MPEG-4 RTP payload has no access-unit header.");
            }
            if (scan.IsEmpty)
            {
                if (first.Size == 0 || first.Size > body.Length || fragmentTime is not null)
                {
                    AcceptFragment(body, timestamp, first, marker);
                    return;
                }
                if (first.Size != body.Length)
                {
                    throw new InvalidDataException("The MPEG-4 RTP access-unit size does not match the payload.");
                }
                using MediaBuffer single = Copy(body);
                output.Add(single, timestamp, 0, first.CompositionDelta, first.DecodeDelta, first.RandomAccess);
                return;
            }
            long size = RequireSize(first);
            while (scan.TryRead(out RtpAacAuHeader au))
            {
                size += RequireSize(au);
            }
            if (size != body.Length || size == 0)
            {
                throw new InvalidDataException("The MPEG-4 RTP access unit sizes do not match the payload.");
            }

            using MediaBuffer data = Copy(body);
            int offset = 0;
            while (headers.TryRead(out RtpAacAuHeader au))
            {
                Emit(data, offset, au.Size, timestamp, au.Index - first.Index, au);
                offset += au.Size;
            }
        }

        private void AcceptFragment(ReadOnlySpan<byte> payload, MediaTimestamp time, RtpAacAuHeader header, bool marker)
        {
            if (fragmentTime is null)
            {
                fragmentTime = time;
                fragment = header;
            }
            if (damaged)
            {
                return;
            }
            if (payload.IsEmpty || header.Size != fragment.Size || header.Index != fragment.Index ||
                header.DecodeDelta != fragment.DecodeDelta || (header.Size != 0 && payload.Length > header.Size - assembly.Length))
            {
                throw new InvalidDataException("The MPEG-4 RTP fragments do not describe the same access unit.");
            }
            if (!format.Fragmentation && (header.Size != payload.Length || !marker))
            {
                throw new InvalidDataException("This MPEG-4 RTP mode does not allow fragmented access units.");
            }

            assembly.Append(payload);
            if (marker)
            {
                if (header.Size == 0 || header.Size == assembly.Length)
                {
                    int length = assembly.Length;
                    using WritableMediaBuffer contents = assembly.Detach();
                    using MediaBuffer completed = contents.Publish(length);
                    output.Add(completed, time, 0, fragment.CompositionDelta, fragment.DecodeDelta, fragment.RandomAccess);
                }
                assembly.Clear();
                fragmentTime = null;
            }
        }

        private static int RequireSize(RtpAacAuHeader header) => header.Size > 0
            ? header.Size : throw new InvalidDataException("An aggregated MPEG-4 RTP access unit has no size.");

        private MediaBuffer Copy(ReadOnlySpan<byte> body)
        {
            using WritableMediaBuffer writable = allocator.Allocate(body.Length);
            body.CopyTo(writable.Span);
            return writable.Publish();
        }

        private void Emit(MediaBuffer data, int offset, int size, MediaTimestamp time, long index, RtpAacAuHeader header)
        {
            using MediaBuffer slice = data.Slice(offset, size);
            output.Add(slice, time, index, header.CompositionDelta, header.DecodeDelta, header.RandomAccess);
        }

        public MediaPacket? Read() => output.Read();

        public void CompleteInput() => output.CompleteInput();

        public void Dispose()
        {
            assembly.Dispose();
            output.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
