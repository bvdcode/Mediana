// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using System.Net;
using System.Net.Sockets;

namespace Mediana
{
    /// <summary>Controls retries for a live source. A successful media delivery resets the delay.</summary>
    public record LiveReconnectOptions
    {
        public TimeSpan InitialDelay { get; init; } = TimeSpan.FromMilliseconds(500);
        public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(10);
        /// <summary>Maximum retries without a decoded picture or PCM block. Null allows continued retries.</summary>
        public int? MaxRetries { get; init; }
        /// <summary>Apply to opening each reader, including transport negotiation.</summary>
        public TimeSpan? ConnectTimeout { get; init; }
        /// <summary>Apply to each packet read, excluding queue and codec time.</summary>
        public TimeSpan? ReadTimeout { get; init; }
        /// <summary>When false, a clean EOF drains the session and completes playback.</summary>
        public bool ReconnectOnEnd { get; init; } = true;
        /// <summary>Overrides transport error classification for opening and reading only.</summary>
        public Func<Exception, bool>? ShouldRetry { get; init; }

        internal void Validate()
        {
            ValidateDuration(InitialDelay, nameof(InitialDelay));
            ValidateDuration(MaxDelay, nameof(MaxDelay));
            ArgumentOutOfRangeException.ThrowIfLessThan(MaxDelay, InitialDelay);
            if (MaxRetries is int maximum) { ArgumentOutOfRangeException.ThrowIfNegative(maximum, nameof(MaxRetries)); }
            if (ConnectTimeout is TimeSpan connect) { ValidateDuration(connect, nameof(ConnectTimeout)); }
            if (ReadTimeout is TimeSpan read) { ValidateDuration(read, nameof(ReadTimeout)); }
        }

        private static void ValidateDuration(TimeSpan duration, string name)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(duration, TimeSpan.FromMilliseconds(1), name);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(duration.TotalMilliseconds, uint.MaxValue - 1d, name);
        }

        internal bool CanRetry(Exception failure) => ShouldRetry?.Invoke(failure) ?? failure switch
        {
            MediaTransportException transport => transport.IsTransient,
            HttpRequestException { StatusCode: HttpStatusCode status } => status is HttpStatusCode.RequestTimeout or
                HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway or
                HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout,
            HttpRequestException http => http.HttpRequestError is HttpRequestError.ConnectionError or
                HttpRequestError.NameResolutionError or HttpRequestError.ResponseEnded,
            FileNotFoundException or DirectoryNotFoundException or PathTooLongException => false,
            IOException or TimeoutException or SocketException => true,
            _ => false
        };
    }
}
