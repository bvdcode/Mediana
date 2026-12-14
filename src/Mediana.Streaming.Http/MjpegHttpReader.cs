// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Diagnostics;
using System.Net.Http.Headers;
using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Streaming.Http
{
    /// <summary>Reads multipart Motion JPEG as complete independent JPEG pictures from HTTP or a borrowed body stream.</summary>
    public class MjpegHttpReader : IContainerReader
    {
        private static readonly HttpClient sharedClient = new(new SocketsHttpHandler { UseCookies = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        private readonly HttpResponseMessage? response;
        private readonly MultipartJpegStream parts;
        private readonly TimeSpan timeout;
        private readonly bool fixedRate;
        private readonly CancellationTokenSource lifetime = new();
        private readonly SemaphoreSlim gate = new(1, 1);
        private long? firstArrival;
        private long index;
        private int disposed;
        private bool failed;

        private MjpegHttpReader(Stream body, MediaTypeHeaderValue? contentType, MediaBufferAllocator allocator,
            MjpegHttpOptions options, TimeBase clock, HttpResponseMessage? response)
        {
            MultipartBoundary boundary = new(contentType, options);
            this.response = response;
            timeout = options.StallTimeout;
            fixedRate = options.FrameRate.HasValue;
            EncodedStreamInfo stream = new(0, MediaKind.Video, "mjpeg", StreamFormats.Mjpeg, clock,
                aspectRatioDescription: new VideoAspectRatioDescription(SampleAspectRatio.Square, isDefault: true));
            Streams = Array.AsReadOnly(new[] { stream });
            parts = new(body, allocator, boundary, options);
        }

        public ContainerInfo Info { get; } = new("mpjpeg");
        public IReadOnlyList<EncodedStreamInfo> Streams { get; }

        /// <summary>Opens an HTTP(S) stream without buffering the response. Disposing the reader closes this response.</summary>
        public static async ValueTask<MjpegHttpReader> OpenAsync(Uri address, MediaBufferAllocator allocator,
            MjpegHttpOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(address);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!address.IsAbsoluteUri || address.Scheme is not ("http" or "https"))
            {
                throw new ArgumentException("A Motion JPEG HTTP or HTTPS URL is required.", nameof(address));
            }
            options ??= new();
            TimeBase clock = options.Validate();
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(options.StallTimeout);
            HttpClient client = options.Client ?? sharedClient;
            HttpResponseMessage? response = null;
            try
            {
                response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                Stream body = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                MjpegHttpReader reader = new(body, response.Content.Headers.ContentType, allocator, options, clock, response);
                response = null;
                return reader;
            }
            catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested &&
                (deadline.IsCancellationRequested || error.InnerException is TimeoutException))
            {
                throw new TimeoutException("Timed out opening the Motion JPEG stream.", error);
            }
            finally { response?.Dispose(); }
        }

        /// <summary>Reads a multipart HTTP body with its original Content-Type. The caller retains ownership of the stream.</summary>
        public static MjpegHttpReader Open(Stream body, string contentType, MediaBufferAllocator allocator,
            MjpegHttpOptions? options = null)
        {
            ArgumentNullException.ThrowIfNull(body);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!body.CanRead) { throw new ArgumentException("The multipart stream is not readable.", nameof(body)); }
            options ??= new();
            return new(body, MediaTypeHeaderValue.Parse(contentType), allocator, options, options.Validate(), null);
        }

        /// <summary>Reads one complete picture. A failed or interrupted read requires disposal.</summary>
        public async ValueTask<MediaPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
            if (!await gate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                throw new InvalidOperationException("Only one multipart read may be active.");
            }
            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
                if (failed) { throw new InvalidOperationException("The multipart reader has failed."); }
                failed = true;
                MediaPacket? packet = !cancellationToken.CanBeCanceled && timeout == Timeout.InfiniteTimeSpan
                    ? await ReadCoreAsync(lifetime.Token).ConfigureAwait(false)
                    : await ReadTimedAsync(cancellationToken).ConfigureAwait(false);
                failed = false;
                return packet;
            }
            finally { gate.Release(); }
        }

        private async ValueTask<MediaPacket?> ReadTimedAsync(CancellationToken token)
        {
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            deadline.CancelAfter(timeout);
            try { return await ReadCoreAsync(deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException error) when (!token.IsCancellationRequested &&
                !lifetime.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException("Timed out waiting for a complete Motion JPEG picture.", error);
            }
        }

        private async ValueTask<MediaPacket?> ReadCoreAsync(CancellationToken token)
        {
            using MediaBuffer? body = await parts.ReadAsync(token).ConfigureAwait(false);
            if (body is null) { return null; }
            token.ThrowIfCancellationRequested();
            TimeBase clock = Streams[0].TimeBase;
            long arrival = Stopwatch.GetTimestamp();
            firstArrival ??= arrival;
            MediaTimestamp timestamp = new(fixedRate ? index : Stopwatch.GetElapsedTime(firstArrival.Value, arrival).Ticks, clock);
            index = checked(index + 1);
            return new(0, body, timestamp, timestamp, fixedRate ? new MediaDuration(1, clock) : null, isKeyFrame: true);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) { return; }
            try { await lifetime.CancelAsync().ConfigureAwait(false); }
            finally
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    using (lifetime)
                    using (response) { parts.Dispose(); }
                }
                finally { gate.Release(); }
                GC.SuppressFinalize(this);
            }
        }
    }
}
