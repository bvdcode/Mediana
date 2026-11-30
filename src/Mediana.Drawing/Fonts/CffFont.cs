// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;

namespace Mediana.Drawing.Fonts
{
    internal partial class CffFont
    {
        private readonly ReadOnlyMemory<byte>[] _glyphs;
        private readonly ReadOnlyMemory<byte>[] _global;
        private readonly ReadOnlyMemory<byte>[] _local;
        private readonly Matrix3x2 _matrix;
        private readonly Dictionary<string, int>? _namedGlyphs;
        private readonly Dictionary<int, int>? _cidGlyphs;
        private readonly int[]? _encodedGlyphs;
        private readonly (ReadOnlyMemory<byte>[] Subroutines, Matrix3x2 Matrix)[]? _fontDictionaries;
        private readonly byte[]? _fontSelect;

        internal CffFont(ReadOnlyMemory<byte> data, int? glyphCount, float units)
        {
            CffData.Check(data.Length, 0, 4);
            if (data.Span[0] != 1 || data.Span[2] < 4) { throw new NotSupportedException("CFF requires a version 1 header."); }
            int position = data.Span[2];
            ReadOnlyMemory<byte>[] names = CffData.Index(data, ref position), top = CffData.Index(data, ref position);
            if (names.Length != 1 || top.Length != 1) { throw new InvalidDataException("OpenType CFF requires one font."); }
            ReadOnlyMemory<byte>[] strings = CffData.Index(data, ref position);
            _global = CffData.Index(data, ref position);
            Dictionary<int, double[]> dictionary = CffData.Dictionary(top[0].Span);
            bool cid = dictionary.ContainsKey(1230);
            if (cid && glyphCount.HasValue) { throw new NotSupportedException("CID-keyed OpenType CFF outlines are not implemented."); }
            if (dictionary.TryGetValue(1206, out double[]? type) && (type.Length != 1 || type[0] != 2))
            { throw new NotSupportedException("CFF requires Type 2 charstrings."); }
            if (!dictionary.TryGetValue(17, out double[]? offset) || offset.Length != 1) { throw new InvalidDataException("Missing CFF CharStrings offset."); }
            position = CffData.Integer(offset[0]);
            _glyphs = CffData.Index(data, ref position);
            if (_glyphs.Length == 0 || glyphCount.HasValue && _glyphs.Length != glyphCount)
            { throw new InvalidDataException("Invalid CFF CharStrings count."); }
            _local = Subroutines(data, dictionary);
            _matrix = FontMatrix(dictionary, units, Matrix3x2.CreateScale(units / 1000));
            if (glyphCount.HasValue) { return; }
            int offsetCharset = Offset(dictionary, 15, 0);
            int[] charset = ReadCharset(data.Span, offsetCharset, _glyphs.Length, cid);
            if (cid)
            {
                _cidGlyphs = [];
                for (int i = 0; i < charset.Length; i++)
                { if (!_cidGlyphs.TryAdd(charset[i], i)) { throw new InvalidDataException("Duplicate CFF CID."); } }
                position = Offset(dictionary, 1236);
                ReadOnlyMemory<byte>[] fontDictionaries = CffData.Index(data, ref position);
                if (fontDictionaries.Length is < 1 or > 256) { throw new InvalidDataException("Invalid CFF Font DICT count."); }
                _fontDictionaries = new (ReadOnlyMemory<byte>[], Matrix3x2)[fontDictionaries.Length];
                for (int i = 0; i < fontDictionaries.Length; i++)
                {
                    Dictionary<int, double[]> settings = CffData.Dictionary(fontDictionaries[i].Span);
                    _fontDictionaries[i] = (Subroutines(data, settings), FontMatrix(settings, 1, Matrix3x2.Identity) * _matrix);
                }
                _fontSelect = ReadFontSelect(data.Span, Offset(dictionary, 1237), _glyphs.Length, fontDictionaries.Length);
            }
            else
            {
                _namedGlyphs = new(StringComparer.Ordinal);
                for (int i = 0; i < charset.Length; i++)
                {
                    int sid = charset[i], custom = sid - CffStandardEncoding.Names.Length;
                    if (custom >= strings.Length) { throw new InvalidDataException("Invalid CFF string identifier."); }
                    string name = custom < 0 ? CffStandardEncoding.Names[sid] : Encoding.ASCII.GetString(strings[custom].Span);
                    if (!_namedGlyphs.TryAdd(name, i)) { throw new InvalidDataException("Duplicate CFF glyph name."); }
                }
                _encodedGlyphs = ReadEncoding(data.Span, Offset(dictionary, 16, 0), charset);
            }
        }

        internal bool IsCid => _cidGlyphs is not null;
        internal int CidGlyph(int cid) => _cidGlyphs!.GetValueOrDefault(cid);
        internal int NamedGlyph(string name) => _namedGlyphs!.GetValueOrDefault(name);
        internal int EncodedGlyph(int code) => _encodedGlyphs![code];
        internal static string StandardGlyphName(int code) => CffStandardEncoding.Names[CffStandardEncoding.Standard[code]];

        private static int Offset(Dictionary<int, double[]> dictionary, int key, int? defaultValue = null)
        {
            if (!dictionary.TryGetValue(key, out double[]? values) && defaultValue.HasValue) { return defaultValue.Value; }
            if (values?.Length != 1) { throw new InvalidDataException("Missing or invalid CFF offset."); }
            return CffData.Integer(values[0]);
        }

        private static ReadOnlyMemory<byte>[] Subroutines(ReadOnlyMemory<byte> data, Dictionary<int, double[]> dictionary)
        {
            if (!dictionary.TryGetValue(18, out double[]? declaration)) { return []; }
            if (declaration.Length != 2) { throw new InvalidDataException("Invalid CFF Private DICT declaration."); }
            int length = CffData.Integer(declaration[0]), start = CffData.Integer(declaration[1]);
            CffData.Check(data.Length, start, length);
            Dictionary<int, double[]> settings = CffData.Dictionary(data.Span.Slice(start, length));
            int local = Offset(settings, 19, -1);
            if (local < 0) { return []; }
            int position = checked(start + local);
            return CffData.Index(data, ref position);
        }

        private static Matrix3x2 FontMatrix(Dictionary<int, double[]> dictionary, float units, Matrix3x2 defaultValue)
        {
            if (!dictionary.TryGetValue(1207, out double[]? matrix)) { return defaultValue; }
            if (matrix.Length != 6) { throw new InvalidDataException("Invalid CFF FontMatrix."); }
            float F(int i)
            {
                double value = matrix[i] * units;
                if (!double.IsFinite(value) || Math.Abs(value) > float.MaxValue) { throw new InvalidDataException("Invalid CFF FontMatrix value."); }
                return (float)value;
            }
            return new(F(0), F(1), F(2), F(3), F(4), F(5));
        }

        internal VectorPath Outline(int glyph)
        {
            if ((uint)glyph >= _glyphs.Length) { throw new InvalidDataException("Invalid CFF glyph index."); }
            if (_fontSelect is not null)
            {
                (ReadOnlyMemory<byte>[] local, Matrix3x2 matrix) = _fontDictionaries![_fontSelect[glyph]];
                return new Type2Outline(local, _global).Read(_glyphs[glyph]).Transform(matrix);
            }
            return new Type2Outline(_local, _global).Read(_glyphs[glyph]).Transform(_matrix);
        }
    }
}
