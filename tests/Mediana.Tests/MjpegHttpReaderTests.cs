// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Mediana.Codecs.Jpeg;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Streaming.Http;

namespace Mediana.Tests
{
    public class MjpegHttpReaderTests
    {
        private const string MediaType = "multipart/x-mixed-replace";
        private const string ContentType = MediaType + "; boundary=\"frame:1\"";

        [Fact]
        public async Task ClientTimeoutIsRetryableAndCallerCancellationRemainsCancellation()
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/live");
            using HttpClient client = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromMilliseconds(500) };
            MediaBufferAllocator allocator = new(65536);
            MjpegHttpOptions options = new() { Client = client, StallTimeout = TimeSpan.FromSeconds(5) };
            using CancellationTokenSource cancelled = new();
            await cancelled.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await MjpegHttpReader.OpenAsync(address, allocator, options, cancelled.Token));

            int attempts = 0;
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory()).Build();
            await using LivePlaybackSession live = engine.ConnectLivePlayback(async (memory, token) =>
            {
                attempts++;
                return await MjpegHttpReader.OpenAsync(address, memory, options, token);
            }, allocator, reconnect: new() { InitialDelay = TimeSpan.FromMilliseconds(1), MaxRetries = 1 });
            await Assert.ThrowsAsync<TimeoutException>(() => live.Completion.WaitAsync(limit.Token));
            Assert.Equal(2, attempts);
            Assert.IsType<TimeoutException>(live.LastError);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ShortReadsRetainBinaryPayloadsAcrossBothFramings(bool oneByte)
        {
            byte[] picture = [0xff, 0xd8, .. "\n--frame:123\r\n--frame:1-x\r\n--frame:1\rz\r\n--other\n--\r\n"u8, .. new byte[60003], 0xff, 0xd9];
            byte[] bytes = [.. "preamble\r\n--frame:1\r\nContent-Type: image/jpeg; charset=binary\r\n\r\n"u8, .. picture,
                .. Encoding.ASCII.GetBytes($"\r\n--frame:1 \t\r\ncOnTeNt-LeNgTh: {picture.Length}\r\n\r\n"),
                .. picture, .. "\r\n--frame:1--\r\nepilogue"u8];
            await using MemoryStream stream = oneByte ? new ShortReadStream(bytes) : new MemoryStream(bytes);
            MediaBufferAllocator allocator = new(512 * 1024, MemoryPool<byte>.Shared);
            await using MjpegHttpReader reader = MjpegHttpReader.Open(stream, ContentType, allocator,
                new() { ValidationMode = MediaValidationMode.Strict, FrameRate = new(30000, 1001), MaxFrameBytes = picture.Length });
            Assert.Equal(StreamFormats.Mjpeg, Assert.Single(reader.Streams).Format);
            using MediaPacket first = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            using MediaPacket second = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            Assert.Null(await reader.ReadPacketAsync());
            Assert.Null(await reader.ReadPacketAsync());
            Assert.Equal(new MediaTimestamp(0, new(1, 1)), first.PresentationTime);
            Assert.Equal(new MediaTimestamp(1001, new(1, 30000)), second.PresentationTime);
            Assert.True(second.IsKeyFrame);
            Assert.Equal(new MediaDuration(1, new(1001, 30000)), first.Duration);
            await reader.DisposeAsync();
            Assert.True(stream.CanRead);
            Assert.Equal(picture, first.Data.ToArray());
            Assert.Equal(picture, second.Data.ToArray());
            first.Dispose();
            second.Dispose();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(MediaValidationMode.Strict)]
        [InlineData(MediaValidationMode.Compatible)]
        public async Task OpeningDelimiterAtEndOfRecordingRequiresRecovery(MediaValidationMode mode)
        {
            List<string> warnings = [];
            await using ShortReadStream stream = new("--frame:1\r\nContent-Type: image/jpeg\r\n\r\n\u0001\r\n--frame:1\r\n"u8.ToArray());
            await using MjpegHttpReader reader = MjpegHttpReader.Open(stream, ContentType, new(long.MaxValue),
                new() { WarningHandler = warnings.Add, ValidationMode = mode });
            using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            Assert.Equal(1, packet.Data.Length);
            if (mode == MediaValidationMode.Strict)
            {
                await Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadPacketAsync());
                Assert.Empty(warnings);
                return;
            }
            Assert.Null(await reader.ReadPacketAsync());
            Assert.Single(warnings);
        }

        [Theory]
        [InlineData(16381)]
        [InlineData(16382)]
        [InlineData(16383)]
        [InlineData(16384)]
        [InlineData(16385)]
        [InlineData(32768)]
        public async Task BoundaryMayCrossAnyReadWindow(int delimiterPosition)
        {
            byte[] start = "--frame:1\r\nContent-Type: image/jpeg\r\n\r\n"u8.ToArray();
            byte[] body = new byte[delimiterPosition - start.Length];
            body.AsSpan().Fill(42);
            body[^1] = 13;
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using MemoryStream stream = new([.. start, .. body, .. "\r\n--frame:1--"u8]);
            await using MjpegHttpReader reader = MjpegHttpReader.Open(stream, ContentType, allocator);
            using MediaPacket packet = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync());
            Assert.Equal(body, packet.Data.ToArray());
            Assert.Null(await reader.ReadPacketAsync());
        }

        [Theory]
        [InlineData("")]
        [InlineData("; boundary=--cam")]
        [InlineData("; boundary=wrong")]
        public async Task CameraLineEndingsAndInconsistentBoundariesAreReportedOnce(string parameters)
        {
            byte[] jpeg = JpegTestData.Image();
            byte[] bytes = [.. "--cam\nContent-Type: text/plain\n\nskip\n--cam\n\n"u8, .. jpeg,
                .. "\n--cam\nContent-Type: Image/Jpeg\n\n"u8, .. jpeg, .. "\n--cam--\n"u8];
            List<string> warnings = [];
            MediaBufferAllocator allocator = new(long.MaxValue);
            await using ShortReadStream stream = new(bytes);
            await using MjpegHttpReader reader = MjpegHttpReader.Open(stream, MediaType + parameters, allocator,
                new() { WarningHandler = warnings.Add });
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new MjpegDecoderFactory()).Build();
            await using VideoSession session = engine.OpenVideo(reader, allocator);
            using VideoFrame first = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            using VideoFrame second = Assert.IsType<VideoFrame>(await session.ReadFrameAsync());
            Assert.Equal((1, 1), (first.Format.Width, first.Format.Height));
            Assert.Equal(first.Data.ToArray(), second.Data.ToArray());
            Assert.Equal(0, first.Timestamp!.Value.Value);
            Assert.True(second.Timestamp!.Value.Value >= 0);
            Assert.Null(first.Duration);
            Assert.Null(await session.ReadFrameAsync());
            Assert.Equal(3, warnings.Count);
            Assert.Equal(3, warnings.Distinct().Count());
        }

        [Theory]
        [InlineData("--frame:1\n\n")]
        [InlineData("--other\r\n\r\n")]
        [InlineData("--frame:1\r\nContent-Length: 1\r\nContent-Length: 2\r\n\r\n")]
        [InlineData("--frame:1\r\nContent-Length: -1\r\n\r\n")]
        [InlineData("--frame:1\r\nContent-Length: 500000000\r\n\r\n")]
        [InlineData("--frame:1\r\nX-Header: 0123456789012345678901234567890123456789\r\n\r\n")]
        [InlineData("--frame:1\r\n\r\n01234567890123456789\r\n--frame:1--\r\n")]
        public async Task RejectsMalformedOrOverBudgetInputWithoutLeaking(string input)
        {
            MediaBufferAllocator allocator = new(65536);
            await using MemoryStream stream = new(Encoding.ASCII.GetBytes(input));
            MjpegHttpOptions options = new() { MaxFrameBytes = 4, MaxHeaderBytes = 48, ValidationMode = MediaValidationMode.Strict };
            await using MjpegHttpReader reader = MjpegHttpReader.Open(stream, ContentType, allocator, options);
            await Assert.ThrowsAsync<InvalidDataException>(async () => await reader.ReadPacketAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await reader.ReadPacketAsync());
            await reader.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData("--frame:1\r\nContent-Length: 15\r\n\r\nab")]
        [InlineData("--frame:1\r\nContent-Length: 2000000000\r\n\r\nab")]
        [InlineData("--frame:1\r\n\r\nabcdef")]
        [InlineData("--frame:1\r\nContent-Type: image/jpeg")]
        public async Task TruncatedStreamNeverPublishesAnIncompletePart(string input)
        {
            MediaBufferAllocator allocator = new(65536);
            await using MemoryStream body = new(Encoding.ASCII.GetBytes(input));
            await using MjpegHttpReader reader = MjpegHttpReader.Open(body, ContentType, allocator);
            await Assert.ThrowsAsync<EndOfStreamException>(async () => await reader.ReadPacketAsync());
            await reader.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task AcceptsOnlyMultipartHttpAndReturnsTheResponseWhileRetainingTheCallerClient()
        {
            MediaBufferAllocator allocator = new(long.MaxValue);
            using UpdateRetryHttpHandler handler = new((request, count) =>
            {
                HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new ByteArrayContent("--frame:1--\r\n"u8.ToArray()) };
                response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(count == 1 ? "image/jpeg" : ContentType);
                return response;
            });
            using HttpClient client = new(handler);
            MjpegHttpOptions options = new() { Client = client };
            Uri address = new("https://example.invalid/camera.mjpg");
            await Assert.ThrowsAsync<NotSupportedException>(async () => await MjpegHttpReader.OpenAsync(address, allocator, options));
            for (int i = 0; i < 2; i++)
            {
                await using MjpegHttpReader reader = await MjpegHttpReader.OpenAsync(address, allocator, options);
                Assert.Null(await reader.ReadPacketAsync());
            }
            Assert.Equal(3, handler.RequestCount);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task LiveHttpDeliversSizedPictureBeforeNextPartAndInterruptsStalledRead(bool timeout)
        {
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(15));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Uri address = new($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/live");
            using SocketsHttpHandler handler = new() { UseProxy = false };
            using HttpClient client = new(handler);
            MediaBufferAllocator allocator = new(long.MaxValue);
            MjpegHttpOptions options = new() { Client = client, StallTimeout = timeout ? TimeSpan.FromSeconds(2) : Timeout.InfiniteTimeSpan };
            Task<MjpegHttpReader> opening = MjpegHttpReader.OpenAsync(address, allocator, options, limit.Token).AsTask();
            using TcpClient peer = await listener.AcceptTcpClientAsync(limit.Token);
            await using NetworkStream wire = peer.GetStream();
            using StreamReader request = new(wire, leaveOpen: true);
            while (await request.ReadLineAsync(limit.Token) is { Length: > 0 }) { }
            byte[] jpeg = JpegTestData.Image();
            string head = $"HTTP/1.1 200 OK\r\nContent-Type: {ContentType}\r\nConnection: close\r\n\r\n" +
                $"--frame:1\r\nContent-Type: image/jpeg\r\nContent-Length: {jpeg.Length}\r\n\r\n";
            await wire.WriteAsync(Encoding.ASCII.GetBytes(head), limit.Token);
            await wire.WriteAsync(jpeg, limit.Token);
            await using MjpegHttpReader reader = await opening;
            using (MediaPacket frame = Assert.IsType<MediaPacket>(await reader.ReadPacketAsync(limit.Token)))
            {
                Assert.Equal(jpeg, frame.Data.ToArray());
            }
            Task<MediaPacket?> waiting = reader.ReadPacketAsync(limit.Token).AsTask();
            await Assert.ThrowsAsync<InvalidOperationException>(async () => await reader.ReadPacketAsync(limit.Token));
            if (timeout)
            {
                await Assert.ThrowsAsync<TimeoutException>(() => waiting);
            }
            else
            {
                await reader.DisposeAsync();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
            }
            await reader.DisposeAsync();
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
