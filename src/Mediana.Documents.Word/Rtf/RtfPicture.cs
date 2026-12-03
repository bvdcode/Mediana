// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;

namespace Mediana.Documents.Word
{
    internal class RtfPicture(int maximumBytes)
    {
        private readonly ArrayBufferWriter<byte> _data = new();
        private string? _format;
        private int _width, _height, _widthGoal, _heightGoal, _scaleX = 100, _scaleY = 100, _nibble = -1;

        internal void Control(string name, int? argument)
        {
            switch (name)
            {
                case "pngblip": Format("png"); break;
                case "jpegblip": Format("jpeg"); break;
                case "picw": _width = Positive(argument); break;
                case "pich": _height = Positive(argument); break;
                case "picwgoal": _widthGoal = Positive(argument); break;
                case "pichgoal": _heightGoal = Positive(argument); break;
                case "picscalex": _scaleX = Positive(argument); break;
                case "picscaley": _scaleY = Positive(argument); break;
                case "piccropl" or "piccropt" or "piccropr" or "piccropb" when argument != 0:
                    throw new NotSupportedException("Cropped RTF pictures are not supported.");
                case "wmetafile" or "emfblip" or "macpict" or "dibitmap" or "wbitmap":
                    throw new NotSupportedException("Unsupported RTF picture format: " + name);
            }
        }

        internal void Binary(ReadOnlySpan<byte> bytes)
        {
            if (_nibble >= 0) { throw new InvalidDataException("RTF picture contains an incomplete hexadecimal byte."); }
            CheckSize(bytes.Length);
            bytes.CopyTo(_data.GetSpan(bytes.Length));
            _data.Advance(bytes.Length);
        }

        internal void HexByte(byte value)
        {
            if (value is (byte)' ' or (byte)'\t') { return; }
            int hex = RtfLexer.Hex(value);
            if (_nibble < 0) { _nibble = hex; return; }
            CheckSize(1);
            _data.GetSpan(1)[0] = (byte)(_nibble * 16 + hex);
            _data.Advance(1);
            _nibble = -1;
        }

        internal WordPicture Picture(string name, WordRunFormat format)
        {
            if (_format is null) { throw new NotSupportedException("RTF picture has no supported format marker."); }
            if (_data.WrittenCount == 0 || _nibble >= 0) { throw new InvalidDataException("Invalid RTF picture data."); }
            if (_format == "png" && !_data.WrittenSpan.StartsWith<byte>([137, 80, 78, 71, 13, 10, 26, 10])
                || _format == "jpeg" && !_data.WrittenSpan.StartsWith<byte>([255, 216, 255]))
            { throw new InvalidDataException("RTF picture bytes do not match their declared format."); }
            double width = _widthGoal > 0 ? _widthGoal / 20d : _width * .75d;
            double height = _heightGoal > 0 ? _heightGoal / 20d : _height * .75d;
            return new(name + "." + _format, _data.WrittenMemory, WordFormatReader.Positive(width * _scaleX / 100),
                WordFormatReader.Positive(height * _scaleY / 100), format, default);
        }

        private void CheckSize(int increment)
        {
            if (increment > maximumBytes - _data.WrittenCount) { throw new InvalidDataException("RTF pictures exceed the embedded image byte limit."); }
        }

        private void Format(string name)
        {
            if (_format is not null) { throw new InvalidDataException("Multiple formats are specified for one RTF picture."); }
            _format = name;
        }

        private static int Positive(int? value) => value is > 0 ? value.Value : throw new InvalidDataException("Invalid RTF picture dimension.");
    }
}
