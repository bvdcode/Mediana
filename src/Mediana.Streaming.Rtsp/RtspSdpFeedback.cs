// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspSdpFeedback
    {
        private readonly HashSet<byte?> nack = [];
        private readonly HashSet<byte?> transport = [];
        private byte? periodic;
        private byte? requested;

        public void ReadCapability(string attribute)
        {
            string[] parts = attribute.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2)
            {
                return;
            }
            byte? payload = null;
            if (parts[0] != "*")
            {
                if (!byte.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out byte type) || type > 127)
                {
                    return;
                }
                payload = type;
            }
            if (parts[1].Equals("nack", StringComparison.OrdinalIgnoreCase))
            {
                nack.Add(payload);
            }
            else if (parts[1].Equals("transport-cc", StringComparison.OrdinalIgnoreCase))
            {
                transport.Add(payload);
            }
        }

        public void ReadExtension(string attribute)
        {
            string[] parts = attribute.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return;
            }
            string[] tag = parts[0].Split('/');
            if (tag.Length > 2 || (tag.Length == 2 && tag[1] is not ("sendrecv" or "sendonly")) ||
                !byte.TryParse(tag[0], NumberStyles.None, CultureInfo.InvariantCulture, out byte id) || id == 0)
            {
                return;
            }
            switch (parts[1])
            {
                case RtpTransportSequence.ExtensionUri:
                    periodic = id;
                    break;
                case RtpTransportSequence.RequestExtensionUri:
                    requested = id;
                    break;
            }
        }

        public bool AllowsNack(byte payload) => nack.Contains(null) || nack.Contains(payload);

        public RtspTransportFeedback? Create(byte payload, RtspTransportFeedbackOptions? options, MediaBufferAllocator allocator)
        {
            if (options is null || (!transport.Contains(null) && !transport.Contains(payload)) ||
                (requested ?? periodic) is not byte id)
            {
                return null;
            }
            return new(id, requested.HasValue, options, allocator);
        }
    }
}
