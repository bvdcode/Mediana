// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Mediana.Codecs.Vp8;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;

namespace Mediana.Tests
{
    public class RtspVp8Tests
    {
        [Theory]
        [InlineData(RtspTransport.InterleavedTcp)]
        [InlineData(RtspTransport.UnicastUdp)]
        public async Task FragmentedStreamMatchesReferenceAcrossSequenceAndTimestampWrap(RtspTransport transport)
        {
            string root = Path.Combine(AppContext.BaseDirectory, "Data", "Vp8");
            byte[] ivf = await File.ReadAllBytesAsync(Path.Combine(root, "motion.ivf"));
            byte[] reference = await File.ReadAllBytesAsync(Path.Combine(root, "motion.yuv"));
            List<byte[]> packets = Fragment(ivf, out int frames);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = RtspTestPeer.ServeAsync(listener, transport, "video",
                "m=video 0 RTP/AVP 96\r\na=rtpmap:96 VP8/90000", packets, timeout.Token);
            MediaBufferAllocator allocator = new(1024 * 1024);
            Uri uri = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");
            await using (RtspReader reader = await RtspReader.OpenAsync(uri, allocator,
                new RtspReaderOptions { Transport = transport }, timeout.Token))
            {
                Assert.Equal("vp8", Assert.Single(reader.Streams).CodecId);
                MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new Vp8DecoderFactory()).Build();
                await using VideoSession session = engine.OpenVideo(reader, allocator, cancellationToken: timeout.Token);
                int offset = 0;
                for (int index = 0; index < frames; index++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync(timeout.Token));
                    Assert.Equal(new MediaTimestamp(index * 3000, new TimeBase(1, 90000)), frame.Timestamp);
                    for (int plane = 0; plane < frame.Planes.Count; plane++)
                    {
                        for (int row = 0; row < frame.Planes[plane].Height; row++)
                        {
                            ReadOnlySpan<byte> pixels = frame.GetRow(plane, row);
                            Assert.True(pixels.SequenceEqual(reference.AsSpan(offset, pixels.Length)));
                            offset += pixels.Length;
                        }
                    }
                }
                Assert.Equal(reference.Length, offset);
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static List<byte[]> Fragment(byte[] ivf, out int frames)
        {
            List<byte[]> packets = [];
            Span<byte> payload = stackalloc byte[180];
            frames = 0;
            for (int offset = 32; offset < ivf.Length; frames++)
            {
                int size = BinaryPrimitives.ReadInt32LittleEndian(ivf.AsSpan(offset));
                offset += 12;
                RtpVp8Packetizer packetizer = new(ivf.AsSpan(offset, size), (ushort)(125 + frames));
                while (packetizer.TryWritePayload(payload, out int written, out bool marker))
                {
                    packets.Add(RtspTestPeer.Packet(packets.Count, (uint)frames * 3000, marker, payload[..written]));
                }
                offset += size;
            }
            return packets;
        }
    }
}
