// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Codecs;
using Mediana.Codecs.Flac;
using Mediana.Containers;
using Mediana.Containers.Flac;
using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.Formats.Audio;
using Mediana.IO;

namespace Mediana.Tests
{
    public class FlacWriterTests
    {
        private static readonly AudioFormat Format = new(48000, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved,
            ["front-left", "front-right"]);
        private static readonly TimeBase Clock = new(1, 48000);

        [Theory]
        [InlineData(true, 4101)]
        [InlineData(false, 4101)]
        [InlineData(true, 5)]
        public async Task NativeFlacPreservesPcmThroughTheLastShortBlock(bool seekable, int samples)
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            using MemoryStream output = new();
            using ObservedWriteStream forwardOnly = new((data, token) => output.WriteAsync(data, token));
            const byte prefix = 31;
            if (seekable) { output.WriteByte(prefix); }
            Stream destination = seekable ? output : forwardOnly;
            bool first = true;
            using (IMediaEncoder<AudioFrame> encoder = new FlacEncoderFactory().Create(Format, Clock, allocator, 3))
            await using (IContainerWriter writer = new FlacWriterFactory().Create(destination, [encoder.Stream], allocator))
            {
                MediaOperationProgress result = await MediaOperations.EncodeAudioAsync(ReadAsync, encoder, writer);
                Assert.Equal(samples > 4096 ? 2 : 1, result.Packets);
            }

            Assert.Equal(0, allocator.AllocatedBytes);
            Assert.False(forwardOnly.WasDisposed);
            Assert.Equal(output.Length, output.Position);
            int start = seekable ? 1 : 0;
            byte[] file = output.ToArray();
            if (seekable) { Assert.Equal(prefix, file[0]); }
            Assert.True(file.AsSpan(start, 4).SequenceEqual("fLaC"u8));
            ReadOnlySpan<byte> metadataHeader = [0, 0, 0, FlacConfiguration.StreamInfoBytes];
            Assert.True(file.AsSpan(start + 4, 4).SequenceEqual(metadataHeader));
            FlacConfiguration streamInfo = FlacConfiguration.ReadStreamInfo(file.AsSpan(start + 8, FlacConfiguration.StreamInfoBytes));
            int commentOffset = start + 8 + FlacConfiguration.StreamInfoBytes;
            Assert.Equal(0x84, file[commentOffset]);
            int commentLength = file[commentOffset + 1] << 16 | file[commentOffset + 2] << 8 | file[commentOffset + 3];
            VorbisComments comments = VorbisComments.Read(file.AsSpan(commentOffset + 4, commentLength), out int consumed);
            Assert.Equal(commentLength, consumed);
            Assert.Equal("0x3", Assert.Single(Assert.Single(comments.Tags).Values));
            Assert.Equal(FlacConfiguration.ChannelMaskCommentName, Assert.Single(comments.Tags).Name);
            Assert.Equal(seekable ? samples : 0, streamInfo.TotalSamples);
            if (seekable)
            {
                Assert.InRange(streamInfo.MinimumFrameBytes, 1, streamInfo.MaximumFrameBytes);
                if (samples < 4096)
                {
                    Assert.Equal(file.Length - commentOffset - 4 - commentLength, streamInfo.MinimumFrameBytes);
                    Assert.Equal(streamInfo.MinimumFrameBytes, streamInfo.MaximumFrameBytes);
                }
            }
            else
            {
                Assert.Equal(0, streamInfo.MinimumFrameBytes);
                Assert.Equal(0, streamInfo.MaximumFrameBytes);
            }

            MediaEngine engine = new MediaEngineBuilder().AddContainer(new FlacReaderFactory())
                .AddAudioDecoder(new FlacDecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(new MemoryStream(file[start..], writable: false));
            await using (AudioSession session = await engine.OpenAudioAsync(source, allocator, new(), streamIndex: null))
            {
                int position = 0;
                while (await session.ReadFrameAsync() is AudioFrame frame)
                {
                    using (frame)
                    {
                        Assert.Equal(new MediaTimestamp(position, Clock), frame.Timestamp);
                        ReadOnlySpan<int> values = MemoryMarshal.Cast<byte, int>(frame.GetPlane(0).Span);
                        for (int index = 0; index < values.Length; index++)
                        {
                            Assert.Equal(Sample(position * 2 + index) << 16, values[index]);
                        }
                        position += frame.SamplesPerChannel;
                    }
                }
                Assert.Equal(samples, position);
            }
            Assert.Equal(0, allocator.AllocatedBytes);

            ValueTask<AudioFrame?> ReadAsync(CancellationToken _)
            {
                if (!first) { return ValueTask.FromResult<AudioFrame?>(null); }
                first = false;
                return ValueTask.FromResult<AudioFrame?>(CreateFrame(allocator, samples));
            }
        }

        [Fact]
        public async Task CancellationAndInvalidPacketsLeaveTheDestinationRetryable()
        {
            MediaBufferAllocator allocator = new(4 * 1024 * 1024);
            using IMediaEncoder<AudioFrame> encoder = new FlacEncoderFactory().Create(Format, Clock, allocator);
            using MemoryStream output = new();
            await using IContainerWriter writer = new FlacWriterFactory().Create(output, [encoder.Stream], allocator);
            using AudioFrame frame = CreateFrame(allocator, 5);
            Assert.Equal(CodecInputStatus.Accepted, encoder.TrySend(frame));
            encoder.CompleteInput();
            using MediaPacket packet = encoder.Receive().Value;
            using MediaPacket invalid = packet.RetainWithDuration(new(6, Clock));
            await Assert.ThrowsAsync<OperationCanceledException>(() => writer.WritePacketAsync(packet, new(true)).AsTask());
            await Assert.ThrowsAsync<InvalidDataException>(() => writer.WritePacketAsync(invalid).AsTask());
            await Assert.ThrowsAsync<InvalidDataException>(() => writer.CompleteAsync().AsTask());
            Assert.Equal(0, output.Length);
            await writer.WritePacketAsync(packet);
            long length = output.Length;
            await Assert.ThrowsAsync<InvalidDataException>(() => writer.WritePacketAsync(packet).AsTask());
            Assert.Equal(length, output.Length);
            await writer.CompleteAsync();
            Assert.Equal(length, output.Length);
        }

        private static AudioFrame CreateFrame(MediaBufferAllocator allocator, int samples)
        {
            using WritableMediaBuffer writable = allocator.Allocate(Format.GetBufferSize(samples));
            Span<short> data = MemoryMarshal.Cast<byte, short>(writable.Span);
            for (int i = 0; i < data.Length; i++) { data[i] = Sample(i); }
            using MediaBuffer buffer = writable.Publish();
            return new AudioFrame(Format, samples, buffer, new MediaTimestamp(132, Clock));
        }

        private static short Sample(int index) => unchecked((short)(index * 131));
    }
}
