// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Streaming.Rtsp
{
    internal record RtspSessionIdentity(string? Id, TimeSpan Timeout)
    {
        public string Header => Id is null ? string.Empty : "Session: " + Id + "\r\n";

        public static RtspSessionIdentity Parse(string? header)
        {
            int timeout = 60;
            if (header is null)
            {
                return new(null, TimeSpan.FromSeconds(timeout));
            }
            string[] parts = header.Split(';', StringSplitOptions.TrimEntries);
            string id = parts[0];
            if (id.Length == 0 || id.Any(static ch => ch is <= ' ' or >= '\x7f' or ','))
            {
                throw new InvalidDataException("Invalid RTSP session identity.");
            }
            foreach (string parameter in parts.AsSpan(1))
            {
                if (parameter.StartsWith("timeout=", StringComparison.OrdinalIgnoreCase) &&
                    (!int.TryParse(parameter.AsSpan(8), NumberStyles.None, CultureInfo.InvariantCulture, out timeout) || timeout == 0))
                {
                    throw new InvalidDataException("Invalid RTSP session timeout.");
                }
            }
            return new(id, TimeSpan.FromSeconds(timeout));
        }
    }
}
