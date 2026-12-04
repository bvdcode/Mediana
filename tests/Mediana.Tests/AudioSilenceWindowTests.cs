// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Processing.Audio;

namespace Mediana.Tests
{
    public class AudioSilenceWindowTests
    {
        [Fact]
        public async Task AWindowEndingBetweenSampleTicksKeepsTheLastAvailableSample()
        {
            MediaBufferAllocator allocator = new(1024);
            AudioSignalSource source = new(allocator, 8000, 4, (index, _) => index + 1, [4])
            {
                Timestamp = index => new(index, new(1, 8000))
            };
            MediaTimeRange range = new(new(0, new(1, 8000)), new(5, new(1, 32000)));
            using AudioSilenceWindow window = new(source.ReadAsync, source.Format, range, range, allocator);
            using (AudioFrame frame = Assert.IsType<AudioFrame>(await window.ReadAsync(default)))
            {
                Assert.Equal(2, frame.SamplesPerChannel);
                Assert.Equal(2d, PcmSampleAccess.Read(frame, 1, 0));
            }
            Assert.Null(await window.ReadAsync(default));
            Assert.Equal(0, allocator.AllocatedBytes);
        }

        [Fact]
        public async Task SelectsAvailableSamplesAndFillsHeadGapAndTailInTheOriginalPcmFormat()
        {
            MediaBufferAllocator allocator = new(1024);
            AudioFormat format = new(8000, AudioSampleFormat.Unsigned8, AudioStorageLayout.Planar, "front-left", "front-right");
            TimeBase clock = new(1, format.SampleRate);
            int reads = 0;
            using AudioSilenceWindow window = new(ReadAsync, format, new(new(0, clock), new(12, clock)),
                new(new(2, clock), new(10, clock)), allocator);
            List<byte> left = [];
            List<byte> right = [];
            while (await window.ReadAsync(default) is AudioFrame frame)
            {
                using (frame)
                {
                    Assert.Equal(new MediaTimestamp(left.Count, clock), frame.Timestamp);
                    Assert.Same(format, frame.Format);
                    left.AddRange(frame.GetPlane(0).ToArray());
                    right.AddRange(frame.GetPlane(1).ToArray());
                }
            }
            Assert.Equal(new byte[] { 128, 128, 2, 3, 4, 128, 128, 7, 8, 128, 128, 128 }, left);
            Assert.Equal(new byte[] { 128, 128, 12, 13, 14, 128, 128, 17, 18, 128, 128, 128 }, right);
            Assert.Equal(3, reads);
            Assert.Equal(0, allocator.AllocatedBytes);

            ValueTask<AudioFrame?> ReadAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return ++reads switch
                {
                    1 => ValueTask.FromResult<AudioFrame?>(Create(1, [1, 2, 3, 4, 11, 12, 13, 14])),
                    2 => ValueTask.FromResult<AudioFrame?>(Create(7, [7, 8, 17, 18])),
                    _ => ValueTask.FromResult<AudioFrame?>(null)
                };
            }

            AudioFrame Create(long position, ReadOnlySpan<byte> pcm)
            {
                using WritableMediaBuffer writable = allocator.Allocate(pcm.Length);
                pcm.CopyTo(writable.Span);
                using MediaBuffer storage = writable.Publish();
                return new(format, pcm.Length / 2, storage, new(position, clock));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task MissingSamplesDoNotHideInputErrors(bool decoderError)
        {
            MediaBufferAllocator allocator = new(1024);
            AudioFormat format = new(8000, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, "front-center");
            TimeBase clock = new(1, format.SampleRate);
            Exception failure = decoderError ? new InvalidDataException("Decoder failed.") : new IOException("Read failed.");
            using AudioSilenceWindow window = new(_ => ValueTask.FromException<AudioFrame?>(failure),
                format, new(new(0, clock), new(12, clock)), new(new(2, clock), new(10, clock)), allocator);
            using (AudioFrame first = Assert.IsType<AudioFrame>(await window.ReadAsync(default)))
            {
                Assert.Equal(2, first.SamplesPerChannel);
            }
            Assert.Same(failure, await Record.ExceptionAsync(async () => await window.ReadAsync(default)));
            Assert.Equal(0, allocator.AllocatedBytes);
        }
    }
}
