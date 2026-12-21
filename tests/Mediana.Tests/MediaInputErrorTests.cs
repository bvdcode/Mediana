// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Tests
{
    public class MediaInputErrorTests
    {
        private static readonly (string Reader, string? File, int Cut, string Format, bool HasHeader)[] Inputs =
        [
            ("ac3", "Ac3/coupled.ac3", 8, "ac3", false),
            ("adts", "Adts/silence-1.aac", 7, "adts", false),
            ("aiff", "Aiff/s8-mono.aiff", 12, "aiff", false),
            ("asf", "ReadSupport/timed-linear.wmv", 16, "asf", false),
            ("av1.annex-b", null, 15, "av1-annexb", false),
            ("av1.obu", "Av1/yuvNoise32.obu", 11, "av1-obu", false),
            ("avi", "ReadSupport/ffv1-small.avi", 12, "avi", false),
            ("flac", "Flac/stereo32.flac", 4, "flac", false),
            ("g729-bit", "G729/synthetic-erasure.bit", 186, "g729-bit", false),
            ("ivf", "Vp8/odd.ivf", 4, "ivf", false),
            ("matroska", "ReadSupport/ffv1-small.mkv", 4, "matroska", false),
            ("mp3", "Mp3/crc-8000-1.mp3", 4, "mp3", false),
            ("mp4", "Mp4/avc-aac.mp4", 8, "mp4", false),
            ("h264", "H264/switching-primary.h264", 15, "h264", true),
            ("hevc", "Heif/wpp-mono.hevc", 76, "hevc", true),
            ("mp2", "Mp2/joint.mp2", 4, "mp2", false),
            ("mpeg1video", "Mpeg1Video/ipb.m1v", 16, "mpeg1video", true),
            ("mpeg2video", "ReadSupport/mpeg2-field-pairs.m2v", 22, "mpeg2video", true),
            ("mpegps", "ReadSupport/timed-mpeg2.mpg", 5, "mpegps", false),
            ("mpegts", "ReadSupport/mpeg2-422.ts", 377, "mpegts", false),
            ("mxf", "Mxf/pcm.mxf", 16, "mxf", false),
            ("ogg", "Ogg/vorbis-stereo.ogg", 4, "ogg", false),
            ("vc3.elementary", "ReadSupport/vc3-lb.vc3", 44, "vc3", false),
            ("wave", "G722/mono.wav", 12, "wave", false)
        ];

        public static IEnumerable<object?[]> Truncations =>
            Inputs.Select(item => new object?[] { item.File, item.Cut, item.Format, item.HasHeader });

        [Fact]
        public void EveryAutomaticReaderHasATruncationCase()
        {
            string[] expected = Inputs.Select(item => item.Reader + ".managed").Order(StringComparer.Ordinal).ToArray();
            foreach (MediaEngine engine in new[] { MediaCatalog.Probe(null), MediaCatalog.Preview(null), MediaCatalog.Streaming(null) })
            {
                Assert.Equal(expected, engine.ContainerImplementations.Order(StringComparer.Ordinal));
            }
        }

        [Theory]
        [MemberData(nameof(Truncations))]
        public async Task RecognizedContainersReportTruncatedStructuresWhenConsumed(string? file, int cut, string format, bool hasHeader)
        {
            byte[] bytes = file is null ? Av1ElementaryReaderTests.AnnexBBlackPicture.ToArray() :
                await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", file));
            using MemoryStream complete = new(bytes, writable: false);
            Assert.Equal(format, (await MediaFile.ProbeAsync(complete)).Container?.FormatId);
            using MemoryStream truncated = new(bytes, 0, cut, writable: false);
            if (hasHeader)
            {
                Assert.Equal(format, (await MediaFile.ProbeAsync(truncated)).Container?.FormatId);
                await Assert.ThrowsAsync<NotSupportedException>(() => OpenHlsAsync(complete));
                await Assert.ThrowsAsync<NotSupportedException>(() => OpenHlsAsync(truncated));
                await Assert.ThrowsAsync<InvalidDataException>(() => MediaFile.ExtractFrameAsync(truncated, Stream.Null));
                await Assert.ThrowsAsync<InvalidDataException>(() => ExportPreviewAsync(truncated));
            }
            else
            {
                await AssertAllAsync<InvalidDataException>(truncated);
            }
            Assert.Equal(0, truncated.Position);

            EndOfStreamException failure = new();
            using FailingReadStream interrupted = new(bytes) { Failure = failure, FailureOffset = cut };
            await AssertStreamFailureAsync(interrupted, failure);
            Assert.Equal(0, interrupted.Position);
        }

        [Theory]
        [InlineData(5)]
        [InlineData(41)]
        [InlineData(51)]
        public async Task MatroskaTruncationHasTheSameMeaningInsideAndBetweenElementHeaders(int cut)
        {
            byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Data", "ReadSupport", "ffv1-small.mkv"));
            using MemoryStream stream = new(bytes, 0, cut, writable: false);
            await AssertAllAsync<InvalidDataException>(stream);
        }

        [Fact]
        public async Task InvalidElementSizeIsCorruptEvenWhenBytesRemain()
        {
            using MemoryStream stream = new([0x1A, 0x45, 0xDF, 0xA3, 0x00, 0x81, 0x01, 0x02]);
            await AssertAllAsync<InvalidDataException>(stream);
        }

        [Fact]
        public async Task InsufficientSignatureAndUnknownFormatRemainUnsupported()
        {
            using MemoryStream unknown = new([0xFF, 0xFE, 0xFC, 0x01, 0x03, 0x04, 0x08, 0x11]);
            using MemoryStream prefix = new([0x1A, 0x45, 0xDF]);
            await AssertAllAsync<NotSupportedException>(unknown);
            await AssertAllAsync<NotSupportedException>(prefix);
        }

        [Theory]
        [InlineData("<svg width=")]
        [InlineData("{\"layers\":[")]
        public async Task TruncatedStructuredPreviewsReportInvalidData(string prefix)
        {
            using MemoryStream input = new(System.Text.Encoding.UTF8.GetBytes(prefix));
            await CheckAsync(() => MediaFile.ProbeAsync(input).AsTask());
            await CheckAsync(() => MediaFile.ExtractFrameAsync(input, Stream.Null));
            await CheckAsync(() => ExportPreviewAsync(input));

            static async Task CheckAsync(Func<Task> operation)
            {
                Exception? error = await Record.ExceptionAsync(operation);
                Assert.NotNull(error);
                Assert.Equal(MediaReadErrorKind.InvalidData, MediaReadErrors.Classify(error));
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task StreamExceptionsRetainIdentityAndOrigin(bool seekable)
        {
            Exception[] failures = [new EndOfStreamException(), new IOException(), new InvalidDataException(),
                new NotSupportedException(), new CueIndexUnavailableException("Source failure"), new OperationCanceledException()];
            foreach (Exception failure in failures)
            {
                using FailingReadStream stream = new([0x1A, 0x45, 0xDF, 0xA3], seekable) { Failure = failure };
                await AssertStreamFailureAsync(stream, failure);
                Assert.True(stream.CanRead);
            }
        }

        [Fact]
        public async Task SegmentReadFailureAfterSuccessfulPlanningRetainsSourceException()
        {
            using FailingReadStream input = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4")) { Failure = null };
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
            {
                SegmentDuration = TimeSpan.FromMilliseconds(500)
            });
            EndOfStreamException failure = new();
            input.Failure = failure;
            Exception? error = await Record.ExceptionAsync(() => session.WriteSegmentAsync(session.SegmentCount - 1, Stream.Null).AsTask());
            Assert.Same(failure, error);
            Assert.Equal(MediaReadErrorKind.Source, MediaReadErrors.Classify(failure));
            Assert.Equal(0, input.Position);
        }

        [Fact]
        public async Task TruncatedPayloadAtSegmentReadIsInvalidData()
        {
            using MeteredReadStream input = new(await Mp4TestData.ReadAsync("avc-aac-on-demand.mp4"));
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(input, new()
            {
                SegmentDuration = TimeSpan.FromMilliseconds(500)
            });
            input.SetLength(0);
            InvalidDataException error = await Assert.ThrowsAsync<InvalidDataException>(() =>
                session.WriteSegmentAsync(session.SegmentCount - 1, Stream.Null).AsTask());
            Assert.Equal(MediaReadErrorKind.InvalidData, MediaReadErrors.Classify(error));
        }

        [Fact]
        public async Task ParserAndCapabilityFailuresHaveDistinctClassifications()
        {
            using MemoryStream truncated = new([0x1A, 0x45, 0xDF, 0xA3]);
            InvalidDataException corrupt = await Assert.ThrowsAsync<InvalidDataException>(() => MediaFile.ProbeAsync(truncated).AsTask());
            Assert.Equal(MediaReadErrorKind.InvalidData, MediaReadErrors.Classify(corrupt));
            using MemoryStream unknown = new([0x00, 0x00]);
            NotSupportedException unsupported = await Assert.ThrowsAsync<NotSupportedException>(() => OpenHlsAsync(unknown));
            Assert.Equal(MediaReadErrorKind.Unsupported, MediaReadErrors.Classify(unsupported));
            Assert.Equal(MediaReadErrorKind.Other, MediaReadErrors.Classify(new MediaMemoryLimitException(2, 1)));
        }

        private static async Task AssertStreamFailureAsync(Stream stream, Exception failure)
        {
            Assert.Same(failure, await Record.ExceptionAsync(() => MediaFile.ProbeAsync(stream).AsTask()));
            Assert.Same(failure, await Record.ExceptionAsync(() => MediaFile.ExtractFrameAsync(stream, Stream.Null)));
            Assert.Same(failure, await Record.ExceptionAsync(() => OpenHlsAsync(stream)));
            Assert.Same(failure, await Record.ExceptionAsync(() => ExportPreviewAsync(stream)));
            if (failure is OperationCanceledException)
            {
                Assert.Equal(MediaReadErrorKind.Other, MediaReadErrors.Classify(failure));
            }
            else
            {
                Assert.Equal(MediaReadErrorKind.Source, MediaReadErrors.Classify(failure));
            }
        }

        private static async Task AssertAllAsync<T>(Stream stream) where T : Exception
        {
            await Assert.ThrowsAsync<T>(() => MediaFile.ProbeAsync(stream).AsTask());
            await Assert.ThrowsAsync<T>(() => MediaFile.ExtractFrameAsync(stream, Stream.Null));
            await Assert.ThrowsAsync<T>(() => OpenHlsAsync(stream));
            await Assert.ThrowsAsync<T>(() => ExportPreviewAsync(stream));
        }

        private static async Task OpenHlsAsync(Stream stream)
        {
            await using MediaHlsSession session = await MediaFile.OpenHlsAsync(stream);
        }

        private static async Task ExportPreviewAsync(Stream stream)
        {
            MediaBufferAllocator allocator = new(48 * 1024 * 1024);
            try
            {
                await using IByteSource source = stream.CanSeek
                    ? new RandomAccessStreamByteSource(stream, leaveOpen: true)
                    : new StreamByteSource(stream, leaveOpen: true);
                await MediaCatalog.Preview(null).ExportPreviewAsync(source, Stream.Null, ImageEncoders.Png(new()), allocator);
            }
            finally
            {
                Assert.Equal(0, allocator.AllocatedBytes);
            }
        }
    }
}
