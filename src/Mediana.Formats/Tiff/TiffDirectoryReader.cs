// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.ExceptionServices;

namespace Mediana.Formats.Tiff
{
    /// <summary>Shared borrowed TIFF directory structure for image decoding and Exif metadata.</summary>
    internal class TiffDirectoryReader
    {
        internal const int StandardProbeLength = 16;
        internal static bool RecognizesImage(ReadOnlySpan<byte> prefix, long? encodedLength)
        {
            bool littleEndian = prefix.StartsWith("II"u8);
            if (prefix.Length < 4 || !littleEndian && !prefix.StartsWith("MM"u8)) { return false; }
            ushort version = littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(prefix[2..]) :
                BinaryPrimitives.ReadUInt16BigEndian(prefix[2..]);
            if (version is not (42 or 43)) { return false; }
            bool bigTiff = version == 43;
            int headerLength = bigTiff ? StandardProbeLength : 8;
            int minimumDirectory = bigTiff ? 16 : 6;
            if (encodedLength < headerLength + minimumDirectory) { return false; }
            if (prefix.Length < headerLength) { return true; }
            ulong offset;
            if (bigTiff)
            {
                ReadOnlySpan<byte> offsetHeader = littleEndian ? [8, 0, 0, 0] : [0, 8, 0, 0];
                if (!prefix.Slice(4, 4).SequenceEqual(offsetHeader)) { return false; }
                offset = littleEndian ? BinaryPrimitives.ReadUInt64LittleEndian(prefix[8..]) :
                    BinaryPrimitives.ReadUInt64BigEndian(prefix[8..]);
            }
            else
            {
                offset = littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(prefix[4..]) :
                    BinaryPrimitives.ReadUInt32BigEndian(prefix[4..]);
            }
            return offset >= (uint)headerLength &&
                (encodedLength is not long length || offset <= (ulong)(length - minimumDirectory));
        }

        private readonly ReadOnlyMemory<byte> data;
        private readonly Func<ushort, bool>? includeField;
        private readonly Dictionary<ulong, TiffDirectory> directories = [];
        internal IReadOnlyCollection<TiffDirectory> Directories => directories.Values;
        internal bool LittleEndian { get; }
        internal bool BigTiff { get; }
        internal ulong FirstOffset { get; }
        internal int HeaderLength { get; }
        internal TiffHeaderKind HeaderKind { get; }
        internal TiffDirectoryReader(ReadOnlyMemory<byte> data, TiffHeaderKind headerKind = TiffHeaderKind.Standard, Func<ushort, bool>? includeField = null)
        {
            this.data = data;
            this.includeField = includeField;
            LittleEndian = data.Span switch
            {
                [73, 73, ..] => true,
                [77, 77, ..] => false,
                _ => throw new InvalidDataException("Invalid Exif TIFF byte order.")
            };
            HeaderKind = headerKind;
            ushort version = U16(2);
            BigTiff = (headerKind, version) switch
            {
                (TiffHeaderKind.Standard, 42) => false,
                (TiffHeaderKind.Standard, 43) => true,
                (TiffHeaderKind.Olympus, 0x4f52 or 0x5352) => false,
                (TiffHeaderKind.Panasonic, 0x55) => false,
                _ => throw new InvalidDataException("Invalid TIFF identifier for its declared header kind.")
            };
            HeaderLength = headerKind switch
            {
                TiffHeaderKind.Standard => BigTiff ? 16 : 8,
                TiffHeaderKind.Olympus => 8,
                TiffHeaderKind.Panasonic => 24,
                _ => throw new ArgumentOutOfRangeException(nameof(headerKind))
            };
            if (headerKind == TiffHeaderKind.Panasonic && !Slice(8, 16).Span.SequenceEqual(
                new byte[] { 0x88, 0xe7, 0x74, 0xd8, 0xf8, 0x25, 0x1d, 0x4d, 0x94, 0x7a, 0x6e, 0x77, 0x82, 0x2b, 0x5d, 0x6a }))
            { throw new InvalidDataException("Invalid Panasonic RW2 identifier."); }
            if (BigTiff && (U16(4) != 8 || U16(6) != 0)) { throw new InvalidDataException("Invalid BigTIFF offset header."); }
            FirstOffset = BigTiff ? U64(8) : U32(4);
        }
        internal TiffDirectoryReader(ReadOnlyMemory<byte> data, bool littleEndian, ulong firstOffset, int headerLength, Func<ushort, bool>? includeField = null)
        {
            this.data = data; LittleEndian = littleEndian; FirstOffset = firstOffset; HeaderLength = headerLength;
            this.includeField = includeField;
        }
        internal ReadOnlyMemory<byte> Slice(ulong offset, ulong length)
        {
            if (offset > (ulong)data.Length || length > (ulong)data.Length - offset)
            { throw new InvalidDataException("Exif directory or value exceeds its data extent."); }
            return data.Slice((int)offset, (int)length);
        }
        internal TiffDirectory Read(ulong offset, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (directories.TryGetValue(offset, out TiffDirectory? directory)) { return directory; }
            if (offset < (ulong)HeaderLength) { throw new InvalidDataException("Exif directory overlaps the TIFF header."); }
            int countSize = BigTiff ? 8 : 2, entrySize = BigTiff ? 20 : 12, inline = BigTiff ? 8 : 4;
            ulong count = BigTiff ? U64(offset) : U16(offset);
            if (count > (ulong)data.Length / (uint)entrySize) { throw new InvalidDataException("TIFF directory count exceeds its input."); }
            Slice(offset, (ulong)countSize + count * (uint)entrySize + (uint)inline);
            Dictionary<ushort, TiffField> fields = [];
            for (ulong index = 0; index < count; index++)
            {
                token.ThrowIfCancellationRequested();
                ulong entry = offset + (uint)countSize + index * (uint)entrySize;
                ushort tag = U16(entry);
                if (includeField is not null && !includeField(tag)) { continue; }
                ushort type = U16(entry + 2);
                ulong elements = BigTiff ? U64(entry + 4) : U32(entry + 4);
                TiffField field;
                try { field = ReadField(tag, type, elements, entry, inline); }
                catch (Exception error) when (includeField is not null && error is InvalidDataException or NotSupportedException)
                {
                    // A projected directory can contain several independent preview extents.
                    // Report an unreadable value when the corresponding extent is evaluated.
                    field = new(tag, type, elements, default, LittleEndian, 0, ExceptionDispatchInfo.Capture(error));
                }
                if (!fields.TryAdd(tag, field))
                { throw new InvalidDataException("Duplicate TIFF directory tag."); }
            }
            ulong next = offset + (uint)countSize + count * (uint)entrySize;
            directory = new(fields, BigTiff ? U64(next) : U32(next));
            directories.Add(offset, directory); return directory;
        }
        private TiffField ReadField(ushort tag, ushort type, ulong elements, ulong entry, int inline)
        {
            int size = TiffField.Size(type);
            if (elements > (ulong)data.Length / (uint)size) { throw new InvalidDataException("Exif value exceeds the supported byte range."); }
            ulong bytes = elements * (uint)size, location = entry + (BigTiff ? 12u : 8u);
            if (bytes > (uint)inline)
            {
                location = BigTiff ? U64(location) : U32(location);
                if (location < (ulong)HeaderLength) { throw new InvalidDataException("Exif value overlaps the TIFF header."); }
            }
            return new(tag, type, elements, Slice(location, bytes), LittleEndian, location);
        }
        private ushort U16(ulong position) => LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(Slice(position, 2).Span) : BinaryPrimitives.ReadUInt16BigEndian(Slice(position, 2).Span);
        private uint U32(ulong position) => LittleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(Slice(position, 4).Span) : BinaryPrimitives.ReadUInt32BigEndian(Slice(position, 4).Span);
        private ulong U64(ulong position) => LittleEndian ? BinaryPrimitives.ReadUInt64LittleEndian(Slice(position, 8).Span) : BinaryPrimitives.ReadUInt64BigEndian(Slice(position, 8).Span);
    }
}
