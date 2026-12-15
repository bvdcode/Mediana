// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;

namespace Mediana.Streaming.Rtsp
{
    internal record RtspSdp(string? Control, List<RtspSdpMedia> Media)
    {
        public static RtspSdp Parse(ReadOnlySpan<byte> body)
        {
            List<RtspSdpMedia> media = [];
            string? control = null;
            RtspSdpMedia? current = null;
            List<string> extensions = [];
            using StringReader lines = new(Encoding.UTF8.GetString(body));
            if (lines.ReadLine() != "v=0")
            {
                throw new InvalidDataException("Expected an SDP version 0 session description.");
            }
            while (lines.ReadLine() is string line)
            {
                if (line.StartsWith("m=", StringComparison.Ordinal))
                {
                    current = RtspSdpMedia.Parse(media.Count, line[2..]);
                    foreach (string extension in extensions)
                    {
                        current.ReadAttribute(extension);
                    }
                    media.Add(current);
                }
                else if (current is null && line.StartsWith("a=extmap:", StringComparison.Ordinal))
                {
                    extensions.Add(line[2..]);
                }
                else if (line.StartsWith("a=control:", StringComparison.Ordinal))
                {
                    string value = line[10..].Trim();
                    if (current is null)
                    {
                        control = value;
                    }
                    else
                    {
                        current.Control = value;
                    }
                }
                else if (line.StartsWith("a=", StringComparison.Ordinal))
                {
                    current?.ReadAttribute(line[2..]);
                }
            }
            return new(control, media);
        }
    }
}
