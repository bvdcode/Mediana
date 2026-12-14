// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using System.Text;
using Mediana.Codecs.G726;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Formats.Audio;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class LiveConnectionRtspTests
    {
        [Fact]
        public async Task FailedDescribeIsRetriedBeforeReceivingAudio()
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = ServeAsync(listener, timeout.Token);
            MediaBufferAllocator allocator = new(512 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddAudioDecoder(new G726DecoderFactory()).Build();
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/example");
            await using (LivePlaybackSession live = engine.ConnectLivePlayback(
                async (memory, token) => await RtspReader.OpenAsync(address, memory, cancellationToken: token),
                allocator, new() { EnableAudio = true, EnableVideo = false },
                new() { InitialDelay = TimeSpan.FromMilliseconds(1), MaxRetries = 1, ReconnectOnEnd = false }))
            {
                for (int i = 0; i < 3; i++)
                {
                    using AudioFrame block = Assert.IsType<AudioFrame>(await live.ReadAudioAsync(timeout.Token));
                    Assert.Equal(160, block.SamplesPerChannel);
                    Assert.Equal(160 * i, block.Timestamp?.Value);
                }
                RtspRequestException failure = Assert.IsType<RtspRequestException>(live.LastError);
                Assert.Equal("DESCRIBE", failure.Method);
                Assert.Equal(503, failure.StatusCode);
                Assert.Equal(0, live.Reconnects);
                Assert.Equal(LiveConnectionState.Playing, live.State);
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task ServeAsync(TcpListener listener, CancellationToken token)
        {
            using (TcpClient request = await listener.AcceptTcpClientAsync(token))
            {
                await using NetworkStream stream = request.GetStream();
                using StreamReader headers = new(stream, Encoding.ASCII, leaveOpen: true);
                Assert.StartsWith("DESCRIBE ", await headers.ReadLineAsync(token), StringComparison.Ordinal);
                while (await headers.ReadLineAsync(token) is { Length: > 0 }) { }
                await stream.WriteAsync("RTSP/1.0 503 Service Unavailable\r\nCSeq: 1\r\nContent-Length: 0\r\n\r\n"u8.ToArray(), token);
            }
            G726Configuration format = new(32000, G726Packing.LeastSignificantFirst);
            await RtspTestPeer.ServeAsync(listener, RtspTransport.InterleavedTcp, format, new byte[format.GetPayloadSize(480)], token);
        }
    }
}
