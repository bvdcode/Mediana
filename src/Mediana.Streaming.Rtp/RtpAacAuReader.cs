// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    internal ref struct RtpAacAuReader
    {
        private readonly RtpAacFormat format;
        private RtpBitReader headers;
        private long index;
        private bool first;

        public RtpAacAuReader(ReadOnlySpan<byte> data, RtpAacFormat format, out ReadOnlySpan<byte> media)
        {
            this.format = format;
            first = true;
            index = 0;
            int offset = 0;
            if (format.HasHeaders)
            {
                if (data.Length < 2)
                {
                    throw new InvalidDataException("The MPEG-4 RTP access-unit header length is missing.");
                }
                int bitLength = BinaryPrimitives.ReadUInt16BigEndian(data);
                offset = 2 + (bitLength + 7) / 8;
                if (bitLength == 0 || offset > data.Length ||
                    (bitLength % 8 != 0 && (data[offset - 1] & ((1 << (8 - bitLength % 8)) - 1)) != 0))
                {
                    throw new InvalidDataException("The MPEG-4 RTP access-unit headers are invalid.");
                }
                headers = new(data[2..offset], bitLength);
            }
            else
            {
                headers = new([], 0);
            }
            media = data[offset..];
            if (format.AuxiliarySizeLength != 0)
            {
                RtpBitReader auxiliary = new(media, checked(media.Length * 8));
                int size = auxiliary.Read(format.AuxiliarySizeLength);
                auxiliary.Skip(size);
                media = media[((auxiliary.Position + 7) / 8)..];
            }
        }

        public readonly bool IsEmpty => headers.Remaining == 0;

        public bool TryRead(out RtpAacAuHeader au)
        {
            au = default;
            if (headers.Remaining == 0)
            {
                return false;
            }
            int size = format.SizeLength != 0 ? headers.Read(format.SizeLength) : format.ConstantSize;
            uint serial = unchecked((uint)headers.Read(first ? format.IndexLength : format.IndexDeltaLength));
            if (size < 0)
            {
                throw new InvalidDataException("The MPEG-4 RTP access unit size exceeds the supported integer range.");
            }
            if (!first && serial != 0 && format.MaxDisplacement == 0)
            {
                throw new InvalidDataException("The MPEG-4 RTP stream interleaves access units without signaling displacement.");
            }
            index = first ? serial : index + serial + 1;
            int? composition = ReadDelta(format.CompositionDeltaLength);
            if (first && composition is not null)
            {
                throw new InvalidDataException("The first MPEG-4 RTP access unit uses the RTP timestamp.");
            }
            int decode = ReadDelta(format.DecodeDeltaLength) ?? 0;
            bool? random = format.RandomAccess ? headers.Read(1) != 0 : null;
            au = new(size, index, composition, decode, random);
            first = false;
            return true;
        }

        private int? ReadDelta(int length) => length != 0 && headers.Read(1) != 0 ? headers.ReadSigned(length) : null;
    }
}
