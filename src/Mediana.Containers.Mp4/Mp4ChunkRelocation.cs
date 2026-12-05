// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.IsoBmff;

namespace Mediana.Containers.Mp4
{
    internal static class Mp4ChunkRelocation
    {
        public static void WriteMovie(Mp4BoxWriter writer, ReadOnlyMemory<byte> movie, bool promoteOffsets, Func<ulong, ulong>? relocate, CancellationToken token) =>
            WriteContainer(writer, "moov", movie, promoteOffsets, relocate, token);

        private static void WriteContainer(Mp4BoxWriter writer, string parent, ReadOnlyMemory<byte> bytes,
            bool promoteOffsets, Func<ulong, ulong>? relocate, CancellationToken token)
        {
            int start = writer.Begin(parent);
            IsoBmffBoxReader reader = new(bytes);
            while (!reader.Remaining.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                int offset = reader.Position;
                reader.TryRead(out IsoBmffBox box);
                string type = box.TypeName;
                switch (parent, type)
                {
                    case ("moov", "trak") or ("trak", "mdia") or ("mdia", "minf") or ("minf", "stbl") or ("minf", "dinf"):
                        WriteContainer(writer, type, box.Payload, promoteOffsets, relocate, token);
                        break;
                    case ("stbl", "stco") or ("stbl", "co64"):
                        WriteOffsets(writer, box.Payload.Span, type == "co64" ? 8 : 4, promoteOffsets, relocate, token);
                        break;
                    case ("moov", "mvex") or ("moov", "cmov") or (_, "saio") or (_, "iloc"):
                        throw new NotSupportedException($"Relocation of the MP4 '{type}' box is not supported.");
                    default:
                        if (type == "meta") { ValidateMetadata(box.Payload); }
                        if (type == "udta") { ValidateUserData(box.Payload); }
                        if (parent == "dinf" && type == "dref") { ValidateLocalReferences(box.Payload); }
                        writer.Bytes(bytes.Span[offset..reader.Position]);
                        break;
                }
            }
            writer.End(start);
        }

        internal static void ValidateMetadata(ReadOnlyMemory<byte> payload)
        {
            bool quickTime = payload.Length >= 8 && payload.Span.Slice(4, 4).SequenceEqual("hdlr"u8);
            if (!quickTime) { Mp4Binary.FullBox(payload.Span); }
            IsoBmffBoxReader reader = new(quickTime ? payload : payload[4..]);
            while (reader.TryRead(out IsoBmffBox item))
            {
                if (item.TypeName == "iloc") { throw new NotSupportedException("Relocation of MP4 metadata item offsets is not supported."); }
            }
        }

        private static void ValidateUserData(ReadOnlyMemory<byte> payload)
        {
            IsoBmffBoxReader reader = new(payload);
            while (!reader.Remaining.IsEmpty)
            {
                if (reader.Remaining.Length == 4 && Mp4Binary.UInt32(reader.Remaining.Span, 0) == 0) { return; }
                reader.TryRead(out IsoBmffBox item);
                if (item.TypeName == "meta") { ValidateMetadata(item.Payload); }
            }
        }

        private static void ValidateLocalReferences(ReadOnlyMemory<byte> data)
        {
            if (data.Length < 8) { throw new InvalidDataException("Invalid MP4 data references."); }
            IsoBmffBoxReader reader = new(data[8..]);
            uint count = 0;
            while (reader.TryRead(out IsoBmffBox entry))
            {
                if (entry.Payload.Length < 4 || (Mp4Binary.UInt32(entry.Payload.Span, 0) & 1) == 0)
                { throw new NotSupportedException("Faststart relocation requires self-contained track data."); }
                count++;
            }
            if (count != Mp4Binary.UInt32(data.Span, 4)) { throw new InvalidDataException("Invalid MP4 data reference count."); }
        }

        private static void WriteOffsets(Mp4BoxWriter writer, ReadOnlySpan<byte> bytes, int width, bool promoteOffsets, Func<ulong, ulong>? relocate, CancellationToken token)
        {
            if (bytes.Length < 8 || Mp4Binary.UInt32(bytes, 0) != 0 ||
                (long)Mp4Binary.UInt32(bytes, 4) * width != bytes.Length - 8)
            { throw new InvalidDataException("Invalid MP4 chunk offset table."); }
            bool wide = promoteOffsets || width == 8;
            int table = writer.Full(wide ? "co64" : "stco");
            writer.UInt32(Mp4Binary.UInt32(bytes, 4));
            for (int i = 8; i < bytes.Length; i += width)
            {
                token.ThrowIfCancellationRequested();
                ulong value = width == 4 ? Mp4Binary.UInt32(bytes, i) : Mp4Binary.UInt64(bytes, i);
                value = relocate?.Invoke(value) ?? value;
                if (wide) { writer.UInt64(value); }
                else { writer.UInt32(checked((uint)value)); }
            }
            writer.End(table);
        }
    }
}
