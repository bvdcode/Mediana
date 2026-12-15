// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;

namespace Mediana.Streaming.Rtsp
{
    internal static class RtspHeaderParameters
    {
        public static Dictionary<string, string> Read(ref ReadOnlySpan<char> text, char delimiter)
        {
            Dictionary<string, string> parameters = new(StringComparer.OrdinalIgnoreCase);
            while (!text.IsEmpty)
            {
                ReadOnlySpan<char> rest = text.TrimStart();
                string name = ReadToken(ref rest);
                if (rest.IsEmpty || rest[0] != '=')
                {
                    break;
                }
                rest = rest[1..].TrimStart();
                string value = rest.StartsWith("\"", StringComparison.Ordinal) ? ReadQuoted(ref rest) : ReadToken(ref rest);
                if (!parameters.TryAdd(name, value) || !rest.IsEmpty && rest[0] != delimiter)
                {
                    throw new InvalidDataException("Invalid or repeated RTSP header parameter.");
                }
                text = rest.IsEmpty ? default : rest[1..].TrimStart();
            }
            return parameters;
        }

        public static string ReadToken(ref ReadOnlySpan<char> text)
        {
            int length = 0;
            while (length < text.Length && (char.IsAsciiLetterOrDigit(text[length]) || "!#$%&'*+-.^_`|~".Contains(text[length])))
            {
                length++;
            }
            if (length == 0)
            {
                throw new InvalidDataException("An RTSP header token is missing.");
            }
            string token = text[..length].ToString();
            text = text[length..].TrimStart();
            return token;
        }

        private static string ReadQuoted(ref ReadOnlySpan<char> text)
        {
            StringBuilder? builder = null;
            int start = 1;
            for (int i = start; i < text.Length; i++)
            {
                if (text[i] == '"')
                {
                    ReadOnlySpan<char> end = text[start..i];
                    text = text[(i + 1)..].TrimStart();
                    return builder is null ? end.ToString() : builder.Append(end).ToString();
                }
                if (text[i] == '\\')
                {
                    builder ??= new();
                    builder.Append(text[start..i]);
                    start = ++i;
                }
                if (i >= text.Length || char.IsControl(text[i]))
                {
                    throw new InvalidDataException("Invalid character in a quoted RTSP header parameter.");
                }
            }
            throw new InvalidDataException("Unterminated quoted RTSP header parameter.");
        }
    }
}
