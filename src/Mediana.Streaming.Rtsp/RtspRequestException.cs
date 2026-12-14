// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;

namespace Mediana.Streaming.Rtsp
{
    /// <summary>Non-success response to an RTSP request.</summary>
    public class RtspRequestException(string method, int statusCode)
        : MediaTransportException($"RTSP {method} failed with status {statusCode}.",
            statusCode is 408 or 454 or 500 or 502 or 503 or 504)
    {
        public string Method { get; } = method;
        public int StatusCode { get; } = statusCode;
    }
}
