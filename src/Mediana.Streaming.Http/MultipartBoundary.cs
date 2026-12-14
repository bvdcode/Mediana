// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net.Http.Headers;
using System.Text;
using Mediana.Core;

namespace Mediana.Streaming.Http
{
    internal class MultipartBoundary
    {
        private readonly MjpegHttpOptions options;
        private bool warnedLineEnding;
        private bool warnedPart;
        public byte[] Delimiter { get; private set; }

        public MultipartBoundary(MediaTypeHeaderValue? type, MjpegHttpOptions options)
        {
            this.options = options;
            if (type?.MediaType?.Equals("multipart/x-mixed-replace", StringComparison.OrdinalIgnoreCase) != true)
            {
                throw new NotSupportedException("Expected multipart/x-mixed-replace Motion JPEG input.");
            }
            string? boundary = null;
            foreach (NameValueHeaderValue parameter in type.Parameters)
            {
                if (!parameter.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase)) { continue; }
                if (boundary is not null) { throw new InvalidDataException("Duplicate multipart boundary."); }
                boundary = parameter.Value?.Trim('"') ?? string.Empty;
            }
            if (string.IsNullOrEmpty(boundary))
            {
                if (!options.ValidationMode.AllowsRecovery()) { throw new InvalidDataException("Missing multipart boundary."); }
                Delimiter = [];
                return;
            }
            if (!Ascii.IsValid(boundary) || boundary.Length > 72)
            {
                throw new InvalidDataException("Invalid multipart boundary.");
            }
            byte[] bytes = Encoding.ASCII.GetBytes(boundary);
            if (!IsValid(bytes) && !(options.ValidationMode.AllowsRecovery() && bytes.AsSpan().StartsWith("--"u8) && IsValid(bytes.AsSpan(2))))
            {
                throw new InvalidDataException("Invalid multipart boundary.");
            }
            Delimiter = Encoding.ASCII.GetBytes("--" + boundary);
        }

        private static bool IsValid(ReadOnlySpan<byte> value)
        {
            if (value.Length is < 1 or > 70 || value[^1] == ' ') { return false; }
            foreach (byte character in value)
            {
                if (!char.IsAsciiLetterOrDigit((char)character) && !"'()+_,-./:=? "u8.Contains(character)) { return false; }
            }
            return true;
        }

        public ReadOnlySpan<byte> Line(ReadOnlySpan<byte> bytes)
        {
            if (bytes.EndsWith("\r\n"u8)) { return bytes[..^2]; }
            if (!bytes.EndsWith("\n"u8)) { return bytes; }
            AcceptBareNewline();
            return bytes[..^1];
        }

        public void AcceptBareNewline()
        {
            if (warnedLineEnding) { return; }
            Recover("Accepted LF without CR in multipart line endings.");
            warnedLineEnding = true;
        }

        public bool TryMatch(ReadOnlySpan<byte> line, bool first, out bool closing)
        {
            closing = false;
            line = line.TrimEnd(" \t"u8);
            if (!line.StartsWith("--"u8)) { return false; }
            if (Delimiter.Length > 0 && line.StartsWith(Delimiter))
            {
                ReadOnlySpan<byte> suffix = line[Delimiter.Length..];
                if (suffix.IsEmpty) { return true; }
                if (suffix.SequenceEqual("--"u8))
                {
                    closing = true;
                    return true;
                }
            }
            if (!first || !options.ValidationMode.AllowsRecovery() || !IsValid(line[2..])) { return false; }
            Recover("Used the first multipart delimiter because the HTTP boundary was absent or inconsistent.");
            Delimiter = line.ToArray();
            return true;
        }

        public void SkipPart()
        {
            if (warnedPart) { return; }
            Recover("Skipped a non-JPEG part of the Motion JPEG stream.");
            warnedPart = true;
        }

        public void Recover(string message)
        {
            if (!options.ValidationMode.AllowsRecovery()) { throw new InvalidDataException(message); }
            options.WarningHandler?.Invoke(message);
        }
    }
}
