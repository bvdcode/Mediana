// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Images.Dicom
{
    internal ref struct DicomDataSetReader(ReadOnlySpan<byte> data, int position, CancellationToken token)
    {
        internal const uint PixelData = 0x7fe00010;
        private const uint Item = 0xfffee000;
        private const uint ItemEnd = 0xfffee00d;
        private const uint SequenceEnd = 0xfffee0dd;
        private const uint UndefinedLength = uint.MaxValue;
        private const int MaximumSequenceDepth = 32;
        private readonly ReadOnlySpan<byte> bytes = data;

        public bool End => position == bytes.Length;
        public ushort NextGroup => BinaryPrimitives.ReadUInt16LittleEndian(Peek(2));

        public DicomElement Read(bool explicitVr) => ReadElement(explicitVr, 0);

        private DicomElement ReadElement(bool explicitVr, int depth)
        {
            token.ThrowIfCancellationRequested();
            uint tag = ReadTag();
            if ((tag >> 16) == 0xfffe) { throw new InvalidDataException("Unexpected DICOM item tag."); }

            uint length;
            bool sequenceVr = !explicitVr;
            bool implicitItems = !explicitVr;
            if (explicitVr)
            {
                ReadOnlySpan<byte> vr = Take(2);
                if (vr[0] is < (byte)'A' or > (byte)'Z' || vr[1] is < (byte)'A' or > (byte)'Z')
                {
                    throw new InvalidDataException("Invalid DICOM value representation.");
                }

                if (IsShortVr(BinaryPrimitives.ReadUInt16BigEndian(vr)))
                {
                    length = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
                }
                else
                {
                    if (BinaryPrimitives.ReadUInt16LittleEndian(Take(2)) != 0)
                    {
                        throw new InvalidDataException("Invalid reserved bytes in a DICOM element.");
                    }
                    length = ReadLength();
                    implicitItems = vr.SequenceEqual("UN"u8);
                    sequenceVr = implicitItems || vr.SequenceEqual("SQ"u8);
                }
            }
            else
            {
                length = ReadLength();
            }

            int offset = position;
            if (length != UndefinedLength) { return new(tag, offset, Value(length)); }
            if (tag == PixelData) { throw new NotSupportedException("DICOM preview requires native pixel data."); }
            if (!sequenceVr) { throw new InvalidDataException("Undefined DICOM value length outside a sequence."); }
            SkipSequence(!implicitItems, depth + 1);
            return new(tag, offset, []);
        }

        private void SkipSequence(bool explicitVr, int depth)
        {
            if (depth > MaximumSequenceDepth) { throw new InvalidDataException("DICOM sequence nesting is too deep."); }

            while (true)
            {
                token.ThrowIfCancellationRequested();
                uint tag = ReadTag(), length = ReadLength();
                if (tag == SequenceEnd && length == 0) { return; }
                if (tag != Item) { throw new InvalidDataException("Invalid DICOM sequence item or delimiter."); }
                if (length != UndefinedLength)
                {
                    Value(length);
                    continue;
                }

                while (Tag(Peek(4)) != ItemEnd) { ReadElement(explicitVr, depth); }
                Take(4);
                if (ReadLength() != 0) { throw new InvalidDataException("Invalid DICOM item delimiter length."); }
            }
        }

        private uint ReadTag() => Tag(Take(4));

        private static uint Tag(ReadOnlySpan<byte> header) =>
            ((uint)BinaryPrimitives.ReadUInt16LittleEndian(header) << 16) |
            BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);

        private uint ReadLength() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));

        private ReadOnlySpan<byte> Value(uint length)
        {
            if ((length & 1) != 0 || length > int.MaxValue)
            {
                throw new InvalidDataException("Invalid DICOM value length.");
            }
            return Take((int)length);
        }

        private ReadOnlySpan<byte> Peek(int length)
        {
            if (length > bytes.Length - position) { throw new InvalidDataException("Truncated DICOM data element."); }
            return bytes.Slice(position, length);
        }

        private ReadOnlySpan<byte> Take(int length)
        {
            ReadOnlySpan<byte> value = Peek(length);
            position += length;
            return value;
        }

        private static bool IsShortVr(ushort vr) => vr is
            ('A' << 8 | 'E') or ('A' << 8 | 'S') or ('A' << 8 | 'T') or
            ('C' << 8 | 'S') or ('D' << 8 | 'A') or ('D' << 8 | 'S') or ('D' << 8 | 'T') or
            ('F' << 8 | 'D') or ('F' << 8 | 'L') or ('I' << 8 | 'S') or
            ('L' << 8 | 'O') or ('L' << 8 | 'T') or ('P' << 8 | 'N') or
            ('S' << 8 | 'H') or ('S' << 8 | 'L') or ('S' << 8 | 'S') or ('S' << 8 | 'T') or
            ('T' << 8 | 'M') or ('U' << 8 | 'I') or ('U' << 8 | 'L') or ('U' << 8 | 'S');
    }
}
