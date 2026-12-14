// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Mediana.Codecs.Vp9;
using Mediana.Containers.Matroska;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspVp9Tests
    {
        [Theory]
        [InlineData("altref", 0, RtspTransport.InterleavedTcp)]
        [InlineData("high8", 1, RtspTransport.UnicastUdp)]
        [InlineData("main10", 2, RtspTransport.InterleavedTcp)]
        [InlineData("high12", 3, RtspTransport.UnicastUdp)]
        [InlineData("resize", 0, RtspTransport.InterleavedTcp)]
        public async Task WebmViaRtspPreservesReferencePixelsAndTimestamps(string name, int profile, RtspTransport transport)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "Vp9", name);
            string[] hashes = (await File.ReadAllLinesAsync(path + ".sha256"))
                .Where(line => !line.StartsWith('#')).Select(line => line.Split(',')[^1].Trim()).ToArray();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            MediaBufferAllocator allocator = new(32 * 1024 * 1024);
            List<byte[]> packets = [];
            List<MediaTimestamp> times = [];
            await PacketizeAsync(path + ".webm", allocator, packets, times, timeout.Token);
            Assert.Equal(hashes.Length, times.Count);
            if (name == "altref")
            {
                Assert.True(packets.Count(packet => (packet[1] & 0x80) != 0) > times.Count);
            }

            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            bool goodbye = transport == RtspTransport.InterleavedTcp;
            string description = FormattableString.Invariant($"m=video 0 RTP/AVP 96\r\na=rtpmap:96 VP9/90000\r\na=fmtp:96 profile-id={profile}");
            Task server = RtspTestPeer.ServeAsync(listener, transport, "video", description, packets, timeout.Token, goodbye);
            Uri uri = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (RtspReader reader = await RtspReader.OpenAsync(uri, allocator,
                new RtspReaderOptions { Transport = transport }, timeout.Token))
            {
                Assert.Equal("vp9", Assert.Single(reader.Streams).CodecId);
                MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new Vp9DecoderFactory()).Build();
                await using VideoSession session = engine.OpenVideo(reader, allocator, cancellationToken: timeout.Token);
                for (int i = 0; i < times.Count; i++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync(timeout.Token));
                    Assert.Equal(times[i], frame.Timestamp);
                    for (int plane = 0; plane < frame.Planes.Count; plane++)
                    {
                        for (int y = 0; y < frame.Planes[plane].Height; y++)
                        {
                            hash.AppendData(frame.GetRow(plane, y));
                        }
                    }
                    Assert.Equal(hashes[i], Convert.ToHexStringLower(hash.GetHashAndReset()));
                }
                if (goodbye)
                {
                    Assert.Null(await session.ReadFrameAsync(timeout.Token));
                }
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task PacketizeAsync(string path, MediaBufferAllocator allocator, List<byte[]> packets,
            List<MediaTimestamp> times, CancellationToken cancellationToken)
        {
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using MatroskaReader movie = await MatroskaReader.OpenAsync(source, allocator, cancellationToken: cancellationToken);
            ushort? id = 32765;
            byte[] payload = new byte[278];
            long count = movie.GetPacketCount(0);
            for (long index = 0; index < count; index++)
            {
                using MediaPacket unit = await movie.ReadPacketAtAsync(0, index, cancellationToken);
                MediaTimestamp time = unit.PresentationTime!.Value.Rescale(new(1, 90000), TimestampRounding.NearestEven);
                times.Add(time);
                RtpVp9Packetizer sender = new(unit.Data.Span, id);
                while (sender.TryWritePayload(payload, out int length, out bool marker))
                {
                    packets.Add(RtspTestPeer.Packet(packets.Count, checked((uint)time.Value), marker, payload.AsSpan(0, length)));
                }
                id = sender.PictureId;
            }
        }
    }
}
