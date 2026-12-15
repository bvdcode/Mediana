// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Mediana.Codecs.Av1;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspAv1Tests
    {
        [Theory]
        [InlineData("interOrdered", RtspTransport.InterleavedTcp, 5, "41113bbfd9a70a775f75b50bd8900ba8c294b5cb184751c6edf68263095d48a6")]
        [InlineData("main10Default", RtspTransport.UnicastUdp, 12, "0c4282759d82ba3fd4f2fbdca35ce5613a9958b84ed6a0b54eface00bffe7053")]
        public async Task RtspDeliversEveryMp4PictureAtItsOriginalTime(string name, RtspTransport transport, int count, string digest)
        {
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            MediaBufferAllocator allocator = new(32 * 1024 * 1024);
            List<byte[]> datagrams = [];
            List<MediaTimestamp> times = [];
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Av1", name + ".mp4");
            await using (RandomAccessStreamByteSource source = new(File.OpenRead(path)))
            await using (Mp4Reader movie = await Mp4Reader.OpenAsync(source, allocator, cancellationToken: timeout.Token))
            {
                RtpPacketWriter writer = new(96, 42, 65534);
                byte[] datagram = new byte[384];
                Assert.Equal(count, movie.Tracks[0].SampleCount);
                for (int i = 0; i < count; i++)
                {
                    using MediaPacket sample = await movie.ReadPacketAtAsync(0, i, timeout.Token);
                    MediaTimestamp time = sample.PresentationTime!.Value.Rescale(new(1, 90000), TimestampRounding.NearestEven);
                    times.Add(time);
                    RtpAv1Packetizer sender = new(sample.Data.Span);
                    uint timestamp = unchecked(uint.MaxValue - 79u + (uint)time.Value);
                    while (writer.TryWriteVideo(ref sender, timestamp, datagram, out int size))
                    {
                        datagrams.Add(datagram[..size]);
                    }
                }
            }

            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            bool goodbye = transport == RtspTransport.InterleavedTcp;
            const string description = "m=video 0 RTP/AVP 96\r\na=rtpmap:96 AV1/90000\r\na=fmtp:96 profile=0;level-idx=8;tier=0";
            Task server = RtspTestPeer.ServeAsync(listener, transport, "video", description, datagrams, timeout.Token, goodbye);
            Uri uri = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (RtspReader reader = await RtspReader.OpenAsync(uri, allocator,
                new RtspReaderOptions { Transport = transport }, timeout.Token))
            {
                Assert.Equal("av1", Assert.Single(reader.Streams).CodecId);
                MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new Av1DecoderFactory()).Build();
                await using VideoSession session = engine.OpenVideo(reader, allocator, cancellationToken: timeout.Token);
                foreach (MediaTimestamp time in times)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync(timeout.Token));
                    Assert.Equal(time, frame.Timestamp);
                    for (int plane = 0; plane < frame.Planes.Count; plane++)
                    {
                        for (int row = 0; row < frame.Planes[plane].Height; row++)
                        {
                            hash.AppendData(frame.GetRow(plane, row));
                        }
                    }
                }
                if (goodbye)
                {
                    Assert.Null(await session.ReadFrameAsync(timeout.Token));
                }
            }
            await server;
            Assert.Equal(digest, Convert.ToHexStringLower(hash.GetHashAndReset()));
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
