// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Hevc
{
    internal class NalPayload
    {
        private readonly ReadOnlyMemory<byte> encoded;

        public NalPayload(ReadOnlyMemory<byte> encoded)
        {
            if (!HevcNalHeader.TryRead(encoded.Span, out HevcNalHeader header))
            {
                throw new InvalidDataException("Invalid NAL header.");
            }

            if (header.Layer != 0)
            {
                throw new UnsupportedHevcFeatureException("multilayer HEVC");
            }
            this.encoded = encoded;
            Type = header.Type;
            TemporalId = header.TemporalId;
            byte[] rbsp = new byte[encoded.Length];
            int target = 0;
            int zeros = 0;
            for (int i = 0; i < encoded.Length; i++)
            {
                byte value = encoded.Span[i];
                if ((i >= 2) && (zeros >= 2) && (value == 3))
                {
                    if (i + 1 == encoded.Length && header.IsVcl)
                    {
                        break;
                    }
                    if (i + 1 == encoded.Length || encoded.Span[i + 1] > 3)
                    {
                        throw new InvalidDataException("Invalid emulation-prevention byte.");
                    }

                    zeros = 0;
                    continue;
                }

                rbsp[target++] = value;
                zeros = value == 0 ? zeros + 1 : 0;
            }

            Bytes = new ArraySegment<byte>(rbsp, 0, target);
        }

        public static IEnumerable<NalPayload> ReadAnnexB(ReadOnlyMemory<byte> data)
        {
            int offset = 0;
            while (offset < data.Length)
            {
                if (AnnexBNalReader.Read(data.Span, ref offset, complete: true, out Range unit) != OperationStatus.Done)
                {
                    throw new InvalidDataException("The HEVC Annex B start code or NAL unit is missing.");
                }
                yield return new NalPayload(data[unit]);
            }
        }

        public int Type { get; }
        public ReadOnlyMemory<byte> Encoded => encoded;
        public int TemporalId { get; }
        public ArraySegment<byte> Bytes { get; }

        public ArraySegment<byte>[] Substreams(int rbspOffset, int[] encodedLengths)
        {
            if ((rbspOffset < 0) || (rbspOffset >= Bytes.Count))
            {
                throw new InvalidDataException("HEVC entropy data offset exceeds the NAL payload.");
            }
            int encodedPosition = 0;
            int rbspPosition = 0;
            int zeros = 0;
            while (rbspPosition < rbspOffset)
            {
                Advance();
            }

            ArraySegment<byte>[] streams = new ArraySegment<byte>[encodedLengths.Length + 1];
            for (int i = 0; i < encodedLengths.Length; i++)
            {
                int length = encodedLengths[i];
                if ((length <= 0) || (length >= (encoded.Length - encodedPosition)))
                {
                    throw new InvalidDataException("HEVC entry point exceeds the NAL payload.");
                }
                int end = encodedPosition + length;
                int start = rbspPosition;
                while (encodedPosition < end)
                {
                    Advance();
                }
                streams[i] = Bytes.Slice(start, rbspPosition - start);
            }
            streams[streams.Length - 1] = Bytes.Slice(rbspPosition);
            return streams;

            void Advance()
            {
                byte value = encoded.Span[encodedPosition++];
                if ((encodedPosition > 2) && (zeros >= 2) && (value == 3))
                {
                    zeros = 0;
                    return;
                }
                rbspPosition++;
                zeros = value == 0 ? zeros + 1 : 0;
            }
        }

        public static IReadOnlyList<NalPayload> ReadLengthPrefixed(ReadOnlyMemory<byte> data, int lengthSize)
        {
            if ((lengthSize < 1) || (lengthSize > 4))
            {
                throw new InvalidDataException("Invalid NAL length field size.");
            }
            List<NalPayload> units = new List<NalPayload>();
            int offset = 0;
            while (offset < data.Length)
            {
                if (lengthSize > data.Length - offset)
                {
                    throw new InvalidDataException("Truncated HEVC NAL length field.");
                }
                uint length = 0;
                for (int index = 0; index < lengthSize; index++)
                {
                    length = (length << 8) | data.Span[offset++];
                }
                if (length > data.Length - offset)
                {
                    throw new InvalidDataException("HEVC NAL length exceeds its access unit.");
                }
                units.Add(new NalPayload(data.Slice(offset, (int)length)));
                offset += (int)length;
            }

            return units;
        }
    }
}
