// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;
using Mediana.Streaming.Rtp;
using Mediana.Streaming.Rtsp;
using Mediana.Tests;

namespace Mediana.Codecs.Hevc.Tests
{
    public class HevcRtspTests
    {
        [Theory]
        [InlineData("main8", RtspTransport.InterleavedTcp, true)]
        [InlineData("main10", RtspTransport.InterleavedTcp, false)]
        [InlineData("predictive10", RtspTransport.UnicastUdp, true)]
        [InlineData("predictive10", RtspTransport.UnicastUdp, false)]
        public async Task PublicVideoSessionPreservesPicturesAndPresentationOrder(string name, RtspTransport transport, bool inBand)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", name);
            List<byte[]> packets = [];
            List<MediaTimestamp> times = [];
            string sdp = await PacketizeAsync(path, inBand, packets, times);
            if (transport == RtspTransport.InterleavedTcp)
            {
                Assert.False(times.SequenceEqual(times.Order()));
            }
            times.Sort();
            using MemoryStream expected = new();
            await using (GZipStream compressed = new(File.OpenRead(path + ".yuv.gz"), CompressionMode.Decompress))
            {
                await compressed.CopyToAsync(expected);
            }
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            bool goodbye = transport == RtspTransport.InterleavedTcp;
            Task server = RtspTestPeer.ServeAsync(listener, transport, "video", sdp, packets, timeout.Token, goodbye);
            Uri uri = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            await using (RtspReader reader = await RtspReader.OpenAsync(uri, allocator,
                RtspTestPeer.ReorderedPlayback(transport), timeout.Token))
            {
                EncodedStreamInfo track = Assert.Single(reader.Streams);
                Assert.Equal("hevc", track.CodecId);
                Assert.Equal(StreamFormats.HevcAnnexBAccessUnit, track.Format);
                Assert.Equal(inBand, track.Configuration.IsEmpty);
                MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new HevcDecoderFactory()).Build();
                await using VideoSession session = engine.OpenVideo(reader, allocator, cancellationToken: timeout.Token);
                int offset = 0;
                for (int i = 0; i < times.Count; i++)
                {
                    using VideoFrame frame = Assert.IsType<VideoFrame>(await session.ReadFrameAsync(timeout.Token));
                    Assert.Equal(times[i], frame.Timestamp);
                    offset += HevcDecoderTestInput.VerifyFrame(frame, expected.GetBuffer(), i, name);
                }
                Assert.Equal(expected.Length, offset);
                if (goodbye)
                {
                    Assert.Null(await session.ReadFrameAsync(timeout.Token));
                }
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task LiveStartUsesSeparateParameterPacketsBeforeTheFirstIrap()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Data", "main8");
            List<byte[]> packets = [];
            List<MediaTimestamp> times = [];
            string sdp = await PacketizeAsync(path, true, packets, times, separateParameters: true);
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            using TcpListener listener = new(IPAddress.Loopback, 0);
            listener.Start();
            Task server = RtspTestPeer.ServeAsync(listener, RtspTransport.InterleavedTcp, "video", sdp, packets,
                timeout.Token, sendGoodbye: true);
            Uri uri = new($"rtsp://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/camera");
            MediaBufferAllocator allocator = new(16 * 1024 * 1024);
            MediaEngine engine = new MediaEngineBuilder().AddVideoDecoder(new HevcDecoderFactory()).Build();
            await using (LivePlaybackSession live = engine.ConnectLivePlayback(
                async (memory, token) => await RtspReader.OpenAsync(uri, memory, cancellationToken: token),
                allocator, reconnect: new() { MaxRetries = 0, ReconnectOnEnd = false }))
            {
                await live.Completion.WaitAsync(timeout.Token);
                Assert.True(live.Statistics.SkippedVideoPackets > 0);
                Assert.Equal(times.Count, live.Statistics.DecodedFrames);
                using VideoFrame frame = Assert.IsType<VideoFrame>(live.TakeLatest());
                Assert.Equal(times.Max(), frame.Timestamp);
            }
            await server;
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        private static async Task<string> PacketizeAsync(string path, bool inBand, List<byte[]> packets, List<MediaTimestamp> times,
            bool separateParameters = false)
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path + ".mp4"));
            await using Mp4Reader reader = await Mp4Reader.OpenAsync(source, allocator);
            HevcDecoderConfiguration config = HevcDecoderConfiguration.Read(reader.Streams[0].Configuration);
            string description = "m=video 0 RTP/AVP 96\r\na=rtpmap:96 H265/90000";
            if (!inBand)
            {
                description += "\r\na=fmtp:96 " + string.Join(';', config.Arrays.Where(x => x.Type is 32 or 33 or 34)
                    .Select(array => ParameterName(array.Type) + "=" + string.Join(',', array.Units.Select(nal => Convert.ToBase64String(nal.Span)))));
            }
            byte[] payload = new byte[401];
            for (int i = 0; i < reader.GetPacketCount(0); i++)
            {
                using MediaPacket packet = await reader.ReadPacketAtAsync(0, i);
                MediaTimestamp timestamp = packet.PresentationTime!.Value.Rescale(new(1, 90000), TimestampRounding.NearestEven);
                times.Add(timestamp);
                ReadOnlyMemory<byte> input = packet.Data;
                int lengthSize = config.LengthSize;
                if (i == 0 && inBand)
                {
                    using MemoryStream opening = new();
                    foreach (HevcNalArray array in config.Arrays.Where(x => x.Type is 32 or 33 or 34))
                    {
                        foreach (ReadOnlyMemory<byte> nal in array.Units)
                        {
                            if (separateParameters)
                            {
                                packets.Add(RtspTestPeer.Packet(packets.Count, 0, true, nal.Span));
                                continue;
                            }
                            opening.Write([0, 0, 0, 1]);
                            opening.Write(nal.Span);
                        }
                    }
                    foreach (NalPayload nal in NalPayload.ReadLengthPrefixed(packet.Data, config.LengthSize))
                    {
                        if (separateParameters && nal.Type is 32 or 33 or 34) { continue; }
                        opening.Write([0, 0, 1]);
                        opening.Write(nal.Encoded.Span);
                    }
                    input = opening.ToArray();
                    lengthSize = 0;
                }
                RtpHevcPacketizer sender = new(input, lengthSize);
                while (sender.TryWritePayload(payload, out int written, out bool marker))
                {
                    packets.Add(RtspTestPeer.Packet(packets.Count, checked((uint)timestamp.Value), marker, payload.AsSpan(0, written)));
                }
            }
            return description;
        }

        private static string ParameterName(int type) => type switch
        {
            32 => "sprop-vps",
            33 => "sprop-sps",
            34 => "sprop-pps",
            _ => throw new ArgumentOutOfRangeException(nameof(type))
        };
    }
}
