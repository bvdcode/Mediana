// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;

namespace Mediana.Streaming.Rtp
{
    internal class RtpFormatParameters
    {
        private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

        public RtpFormatParameters(string? parameters)
        {
            if (parameters is null)
            {
                return;
            }
            foreach (string entry in parameters.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                int equals = entry.IndexOf('=');
                if (equals > 0 && !values.TryAdd(entry[..equals].TrimEnd(), entry[(equals + 1)..].Trim()))
                {
                    throw new InvalidDataException("The RTP format repeats a parameter.");
                }
            }
        }

        public string? Get(string name) => values.GetValueOrDefault(name);

        public int ReadNonnegative(string name)
        {
            string? value = Get(name);
            if (value is null)
            {
                return 0;
            }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int result))
            {
                throw new InvalidDataException($"The RTP format parameter {name} must be a nonnegative integer.");
            }
            return result;
        }

        public byte[] ReadHex(string name)
        {
            string? value = Get(name);
            if (string.IsNullOrEmpty(value))
            {
                throw new InvalidDataException($"The RTP format requires the {name} parameter.");
            }
            byte[] bytes = new byte[value.Length / 2];
            if (Convert.FromHexString(value, bytes, out int consumed, out _) != System.Buffers.OperationStatus.Done || consumed != value.Length)
            {
                throw new InvalidDataException($"The RTP format parameter {name} is invalid hexadecimal data.");
            }
            return bytes;
        }
    }
}
