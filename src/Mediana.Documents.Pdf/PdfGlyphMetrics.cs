// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;

namespace Mediana.Documents.Pdf
{
    internal record PdfGlyphMetrics(IReadOnlyDictionary<int, double> Widths, double DefaultWidth, bool Composite, double WidthScale = 0.001)
    {
        internal double Advance(int code, double size, double characterSpace, double wordSpace, double horizontalScale)
        {
            double width = Widths.GetValueOrDefault(code, DefaultWidth);
            double word = !Composite && code == 32 ? wordSpace : 0;
            return (width * WidthScale * size + characterSpace + word) * horizontalScale;
        }

        internal int ReadCode(ReadOnlySpan<byte> bytes, ref int offset)
        {
            if (!Composite) { return bytes[offset++]; }
            if (bytes.Length % 2 != 0) { throw new InvalidDataException("Odd Identity-H string length."); }
            int code = BinaryPrimitives.ReadUInt16BigEndian(bytes[offset..]);
            offset += 2;
            return code;
        }

        internal static PdfGlyphMetrics Read(PdfStorage storage, PdfValue source, CancellationToken token, Action<int> charge)
        {
            string type = storage.Resolve(source.Get("Subtype"), token).Name();
            if (type == "Type3") { return ReadType3(storage, source, token, out _); }
            if (type != "Type0") { return ReadSimple(storage, source, token); }
            if (storage.Resolve(source.Get("Encoding"), token).Text != "Identity-H")
            { throw new NotSupportedException("Text extraction requires an Identity-H composite encoding."); }
            PdfValue descendants = storage.Resolve(source.Get("DescendantFonts"), token);
            if (descendants.Items.Length != 1) { throw new InvalidDataException("Invalid PDF descendant font."); }
            return ReadComposite(storage, storage.Resolve(descendants.Items[0], token), token, charge);
        }

        internal static PdfGlyphMetrics ReadSimple(PdfStorage storage, PdfValue source, CancellationToken token)
        {
            PdfValue descriptor = storage.Resolve(source.Get("FontDescriptor"), token);
            PdfValue missing = storage.Resolve(descriptor.Get("MissingWidth"), token);
            Dictionary<int, double> widths = ReadWidths(storage, source, token, out _);
            return new(widths, missing.Kind == PdfValueKind.Null ? 0 : missing.Numeric(), false);
        }

        internal static PdfGlyphMetrics ReadType3(PdfStorage storage, PdfValue source, CancellationToken token, out Matrix3x2 matrix)
        {
            Dictionary<int, double> widths = ReadWidths(storage, source, token, out int first);
            int last = storage.Resolve(source.Get("LastChar"), token).Integer();
            if (last < first || last > 255 || widths.Count != last - first + 1)
            { throw new InvalidDataException("Invalid Type 3 character range."); }
            matrix = PdfTransform.Read(storage, source.Get("FontMatrix"), token);
            return new(widths, 0, false, matrix.M11);
        }

        private static Dictionary<int, double> ReadWidths(PdfStorage storage, PdfValue source, CancellationToken token, out int first)
        {
            PdfValue values = storage.Resolve(source.Get("Widths"), token);
            PdfValue start = storage.Resolve(source.Get("FirstChar"), token);
            first = start.Kind == PdfValueKind.Null && values.Kind == PdfValueKind.Null ? 0 : start.Integer();
            if (first is < 0 or > 255 || values.Kind is not (PdfValueKind.Null or PdfValueKind.Array) || values.Items.Length > 256 - first)
            { throw new InvalidDataException("Invalid PDF font widths."); }
            Dictionary<int, double> widths = [];
            for (int i = 0; i < values.Items.Length; i++) { widths[first + i] = storage.Resolve(values.Items[i], token).Numeric(); }
            return widths;
        }

        internal static PdfGlyphMetrics ReadComposite(PdfStorage storage, PdfValue source, CancellationToken token, Action<int> charge)
        {
            PdfValue Resolve(PdfValue value) => storage.Resolve(value, token);
            Dictionary<int, double> widths = [];
            PdfValue missing = Resolve(source.Get("DW"));
            PdfValue[] values = Resolve(source.Get("W")).Items;
            for (int i = 0; i < values.Length;)
            {
                int first = Resolve(values[i++]).Integer();
                if ((uint)first > 65535 || i >= values.Length) { throw new InvalidDataException("Invalid PDF CID widths."); }
                PdfValue next = Resolve(values[i++]);
                if (next.Kind == PdfValueKind.Array)
                {
                    if (next.Items.Length > 65536 - first) { throw new InvalidDataException("CID width overflow."); }
                    charge(next.Items.Length);
                    for (int j = 0; j < next.Items.Length; j++) { widths[first + j] = Resolve(next.Items[j]).Numeric(); }
                }
                else
                {
                    int last = next.Integer();
                    if (last < first || last > 65535 || i >= values.Length) { throw new InvalidDataException("Invalid PDF CID width range."); }
                    double width = Resolve(values[i++]).Numeric();
                    charge(last - first + 1);
                    for (int code = first; code <= last; code++) { widths[code] = width; }
                }
            }
            return new(widths, missing.Kind == PdfValueKind.Null ? 1000 : missing.Numeric(), true);
        }
    }
}
