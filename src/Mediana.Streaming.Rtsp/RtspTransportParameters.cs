// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspTransportParameters
    {
        private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        public string Profile { get; }

        public RtspTransportParameters(string header)
        {
            string[] parts = header.Split(';', StringSplitOptions.TrimEntries);
            Profile = parts[0];
            foreach (string part in parts.AsSpan(1))
            {
                int equals = part.IndexOf('=');
                string name = equals < 0 ? part : part[..equals].TrimEnd();
                string value = equals < 0 ? string.Empty : part[(equals + 1)..].Trim();
                if (name.Length == 0 || !values.TryAdd(name, value))
                {
                    throw new InvalidDataException("Invalid RTSP transport parameters.");
                }
            }
            if (values.ContainsKey("multicast"))
            {
                throw new NotSupportedException("RTSP multicast transport is unsupported.");
            }
        }

        public string? Get(string name) => values.GetValueOrDefault(name);

        public (int Rtp, int Rtcp) ReadPair(string name, int minimum, int maximum)
        {
            string? value = Get(name);
            int dash = value?.IndexOf('-') ?? -1;
            if (dash < 1 ||
                !int.TryParse(value.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out int rtp) ||
                !int.TryParse(value.AsSpan(dash + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int rtcp) ||
                rtp < minimum || rtp > maximum || rtcp < minimum || rtcp > maximum || rtp == rtcp)
            {
                throw new InvalidDataException($"Invalid RTSP transport {name} pair.");
            }
            return (rtp, rtcp);
        }
    }
}
