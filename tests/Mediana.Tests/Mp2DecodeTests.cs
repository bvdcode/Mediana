// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Mediana.Codecs;
using Mediana.Codecs.Mp2;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class Mp2DecodeTests
    {
        private static string Data => Path.Combine(AppContext.BaseDirectory, "Data");

        [Theory]
        [InlineData("Mp2/joint.mp2", "joint", 48000, 2)]
        [InlineData("Mp2/mpeg2.mp2", "mpeg2", 22050, 2)]
        [InlineData("Mpeg1Video/ipb.mpg", "ipb-audio", 44100, 1)]
        [InlineData("Mpeg1Video/ipb.ts", "ipb-audio", 44100, 1)]
        public async Task CompleteDecodeMatchesReference(string file, string reference, int rate, int channels)
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Data, file));
            using MemoryStream expected = await OpenReferenceAsync(reference);
            MediaEngine engine = CreateEngine();
            await using IByteSource source = file.EndsWith(".mp2", StringComparison.Ordinal)
                ? new ShortReadSource(input) : new TrackingRandomAccessSource(input, maxRead: 37);
            await using AudioSession session = await engine.OpenAudioAsync(source);
            Assert.Equal("mp2", session.Stream.CodecId);
            TimeBase clock = new(1, rate);
            MediaTimestamp? first = null;
            long samplesPerChannel = 0;
            byte[] referenceFrame = new byte[Mp2FrameHeader.SamplesPerFrame * channels * sizeof(float)];
            float maxError = 0;
            while (await session.ReadFrameAsync() is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(rate, frame.Format.SampleRate);
                    Assert.Equal(channels, frame.Format.Channels.Count);
                    Assert.Equal(Mp2FrameHeader.SamplesPerFrame, frame.SamplesPerChannel);
                    MediaTimestamp time = Assert.IsType<MediaTimestamp>(frame.Timestamp);
                    first ??= time;
                    TimeBase exactClock = TimeBase.Common(clock, first.Value.TimeBase);
                    MediaTimestamp start = first.Value.Rescale(exactClock, TimestampRounding.TowardZero);
                    Assert.Equal(new MediaTimestamp(start.Value + samplesPerChannel * (exactClock.Denominator / rate), exactClock), time);
                    await expected.ReadExactlyAsync(referenceFrame);
                    maxError = Math.Max(maxError, MaxError(frame.GetPlane(0).Span, referenceFrame));
                    samplesPerChannel += frame.SamplesPerChannel;
                }
            }
            Assert.True(samplesPerChannel > 0);
            Assert.Equal(-1, expected.ReadByte());
            Assert.InRange(maxError, 0, 0.00001f);
        }

        [Fact]
        public async Task IndexedSeekReconstructsTheSameSynthesisHistory()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Data, "Mp2", "joint.mp2"));
            MediaEngine engine = CreateEngine();
            await using TrackingRandomAccessSource source = new(input, maxRead: 53);
            MediaInfo info = await engine.ProbeAsync(source);
            AudioStreamMetadata metadata = Assert.IsType<AudioStreamMetadata>(info.StreamMetadata[0]);
            Assert.Equal("Layer II", metadata.CodecProfile?.Name);
            Assert.Equal(new MediaDuration(6912, new(1, 48000)), info.Duration);
            await using AudioSession session = await engine.OpenAudioAsync(source);
            Assert.True(session.CanSeek);
            byte[][] frames = new byte[6][];
            for (int i = 0; i < frames.Length; i++)
            {
                using AudioFrame frame = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                frames[i] = frame.GetPlane(0).ToArray();
            }
            Assert.Null(await session.ReadFrameAsync());
            foreach (int index in new[] { 4, 1, 0, 5 })
            {
                MediaTimestamp timestamp = new(index * Mp2FrameHeader.SamplesPerFrame, new(1, 48000));
                await session.SeekAsync(timestamp);
                using AudioFrame selected = Assert.IsType<AudioFrame>(await session.ReadFrameAsync());
                Assert.Equal(timestamp, selected.Timestamp);
                Assert.Equal(frames[index], selected.GetPlane(0).ToArray());
            }
        }

        [Fact]
        public async Task FragmentsPreserveThePresentationTimeOfTheFirstFrameBeginningInEachPacket()
        {
            byte[] data = await File.ReadAllBytesAsync(Path.Combine(Data, "Mp2", "joint.mp2"));
            Mp2FrameHeader header = Mp2FrameHeader.Read(data);
            TimeBase clock = new(1, 90_000);
            MediaTimestamp origin = new(900, clock);
            MediaTimestamp second = new(4000, clock);
            EncodedStreamInfo stream = new(0, MediaKind.Audio, Mp2FrameHeader.CodecId, StreamFormats.Mp2ByteStream, clock,
                data.AsSpan(0, Mp2FrameHeader.HeaderBytes));
            MediaBufferAllocator allocator = new(long.MaxValue);
            using IMediaCodec<MediaPacket, AudioFrame> decoder = new Mp2DecoderFactory().Create(stream, allocator);
            using MemoryStream expected = await OpenReferenceAsync("joint");
            byte[] reference = new byte[header.ChannelCount * Mp2FrameHeader.SamplesPerFrame * sizeof(float)];

            Send(decoder, allocator, data.AsSpan(0, 2), origin);
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Send(decoder, allocator, data.AsSpan(2, header.FrameBytes - 1), second);
            using (AudioFrame first = decoder.Receive().Value)
            {
                Assert.Equal(origin, first.Timestamp);
                await expected.ReadExactlyAsync(reference);
                Assert.InRange(MaxError(first.GetPlane(0).Span, reference), 0, 0.00001f);
            }
            Assert.Equal(CodecOutputStatus.InputRequired, decoder.Receive().Status);
            Send(decoder, allocator, data.AsSpan(header.FrameBytes + 1), null);
            decoder.CompleteInput();
            for (int i = 0; i < 5; i++)
            {
                using AudioFrame frame = decoder.Receive().Value;
                Assert.Equal(new MediaTimestamp(second.Value + i * 2160, clock), frame.Timestamp);
                await expected.ReadExactlyAsync(reference);
                Assert.InRange(MaxError(frame.GetPlane(0).Span, reference), 0, 0.00001f);
            }
            Assert.Equal(CodecOutputStatus.EndOfStream, decoder.Receive().Status);
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task RejectsCorruptCrcAndTruncatedFrame()
        {
            byte[] input = await File.ReadAllBytesAsync(Path.Combine(Data, "Mp2", "joint.mp2"));
            input[Mp2FrameHeader.HeaderBytes] ^= 1;
            await using ShortReadSource corrupt = new(input);
            await using AudioSession bad = await CreateEngine().OpenAudioAsync(corrupt);
            InvalidDataException crc = await Assert.ThrowsAsync<InvalidDataException>(() => bad.ReadFrameAsync().AsTask());
            Assert.Contains("CRC", crc.Message);

            await using ShortReadSource truncated = new(input[..(Mp2FrameHeader.HeaderBytes + 1)]);
            await using AudioSession partial = await CreateEngine().OpenAudioAsync(truncated);
            await Assert.ThrowsAsync<InvalidDataException>(() => partial.ReadFrameAsync().AsTask());
        }

        private static void Send(IMediaCodec<MediaPacket, AudioFrame> decoder, MediaBufferAllocator allocator,
            ReadOnlySpan<byte> input, MediaTimestamp? time)
        {
            using WritableMediaBuffer writable = allocator.Allocate(input.Length);
            input.CopyTo(writable.Span);
            using MediaBuffer encoded = writable.Publish();
            using MediaPacket packet = new(0, encoded, time);
            Assert.Equal(CodecInputStatus.Accepted, decoder.TrySend(packet));
        }

        private static MediaEngine CreateEngine() => new MediaEngineBuilder()
            .AddContainer(new Mp2ElementaryReaderFactory())
            .AddContainer(new MpegPsReaderFactory())
            .AddContainer(new MpegTsReaderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory())
            .Build();

        private static async Task<MemoryStream> OpenReferenceAsync(string name)
        {
            await using FileStream input = File.OpenRead(Path.Combine(Data, "Mp2", name + ".f32le.gz"));
            await using GZipStream gzip = new(input, CompressionMode.Decompress);
            MemoryStream output = new();
            await gzip.CopyToAsync(output);
            output.Position = 0;
            return output;
        }

        private static float MaxError(ReadOnlySpan<byte> pcm, ReadOnlySpan<byte> reference)
        {
            ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(pcm);
            float error = 0;
            for (int i = 0; i < samples.Length; i++)
            {
                float expected = BinaryPrimitives.ReadSingleLittleEndian(reference[(i * sizeof(float))..]);
                error = Math.Max(error, Math.Abs(samples[i] - expected));
            }
            return error;
        }
    }
}
