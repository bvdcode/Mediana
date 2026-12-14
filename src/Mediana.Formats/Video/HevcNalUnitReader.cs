// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana.Formats.Video
{
    internal struct HevcNalUnitReader(ReadOnlyMemory<byte> data, int lengthSize)
    {
        private int offset;
        public readonly bool IsComplete => offset == data.Length;

        public bool TryRead(out HevcNalHeader header, out ReadOnlyMemory<byte> unit)
        {
            if (offset == data.Length)
            {
                header = default;
                unit = default;
                return false;
            }

            unit = lengthSize == 0 ? ReadAnnexBUnit() : ReadLengthPrefixedUnit();
            header = HevcNalHeader.Read(unit.Span);
            return true;
        }

        private ReadOnlyMemory<byte> ReadAnnexBUnit()
        {
            if (AnnexBNalReader.Read(data.Span, ref offset, complete: true, out Range unit) != OperationStatus.Done)
            {
                throw new InvalidDataException("The HEVC Annex B start code or NAL unit is missing.");
            }
            return data[unit];
        }

        private ReadOnlyMemory<byte> ReadLengthPrefixedUnit()
        {
            if (lengthSize > data.Length - offset)
            {
                throw new InvalidDataException("Truncated HEVC NAL length field.");
            }
            uint length = 0;
            for (int i = 0; i < lengthSize; i++)
            {
                length = (length << 8) | data.Span[offset++];
            }
            if (length > data.Length - offset)
            {
                throw new InvalidDataException("HEVC NAL length exceeds its access unit.");
            }

            ReadOnlyMemory<byte> unit = data.Slice(offset, (int)length);
            offset += (int)length;
            return unit;
        }
    }
}
