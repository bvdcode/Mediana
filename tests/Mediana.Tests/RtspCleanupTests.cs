// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using Mediana.Core.Memory;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspCleanupTests : IRtpDepacketizerFactory
    {
        private readonly List<int> released = [];
        private readonly IOException failure = new("First track disposal failed.");

        IRtpDepacketizer? IRtpDepacketizerFactory.Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            IRtpDepacketizer audio = new RtpAudioDepacketizerFactory().Create(payload, streamIndex, allocator)!;
            return new ObservedRtpDepacketizer(audio, index =>
            {
                released.Add(index);
                if (index == 0)
                {
                    throw failure;
                }
            });
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task FailingDepacketizerStillReleasesOtherTrackAndClosesConnection(bool failSetup)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = RtspTestPeer.ServeTwoTracksAsync(listener, failSetup, timeout.Token);
            Uri address = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/stream");
            MediaBufferAllocator allocator = new(512 * 1024);
            RtspReaderOptions options = new() { Depacketizers = [this] };
            if (failSetup)
            {
                AggregateException errors = await Assert.ThrowsAsync<AggregateException>(async () =>
                    await RtspReader.OpenAsync(address, allocator, options, timeout.Token));
                Assert.Collection(errors.InnerExceptions, error => Assert.IsType<InvalidDataException>(error),
                    error => Assert.Same(failure, error));
            }
            else
            {
                RtspReader reader = await RtspReader.OpenAsync(address, allocator, options, timeout.Token);
                Assert.Same(failure, await Assert.ThrowsAsync<IOException>(async () => await reader.DisposeAsync()));
                await reader.DisposeAsync();
            }
            Assert.Equal([0, 1], released);
            Assert.Equal(0, allocator.AllocatedBytes);
            await server;
        }
    }
}
