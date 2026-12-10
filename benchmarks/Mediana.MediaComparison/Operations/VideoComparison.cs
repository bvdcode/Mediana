// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Buffers;
using Mediana.Core.Memory;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Mediana.Codecs.H264;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.ProRes;
using Mediana.Codecs.Vp8;
using Mediana.Codecs.Vp9;
using Mediana.Codecs.Theora;
using Mediana.Codecs.Mpeg4Visual;
using Mediana.Containers.Ogg;
using Mediana.Containers.Avi;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.OperationComparison
{
    internal static class VideoComparison
    {
        internal static async Task RunAsync(string input, string? destination, bool pooled = false,
            VideoComparisonOutput outputKind = VideoComparisonOutput.FrameHashes,
            int? frameLimit = null, int streamIndex = 0, long budget = 64 * 1024 * 1024, MediaEngine? engine = null,
            bool allowUnknownDuration = false, bool allowUnknownPresentationTime = false)
        {
            if (frameLimit is int limit)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
            }
            using Process process = Process.GetCurrentProcess();
            long allocated = GC.GetTotalAllocatedBytes(true);
            TimeSpan cpu = process.TotalProcessorTime;
            Stopwatch watch = Stopwatch.StartNew();
            engine ??= new MediaEngineBuilder()
                .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
                .AddContainer(new OggReaderFactory()).AddContainer(new AviReaderFactory()).AddContainer(new MatroskaReaderFactory())
                .AddVideoDecoder(new ProResDecoderFactory(new() { RecoverLegacyAlpha = true }))
                .AddVideoDecoder(new Mpeg4DecoderFactory()).AddVideoDecoder(new TheoraDecoderFactory()).AddVideoDecoder(new Vp8DecoderFactory()).AddVideoDecoder(new Vp9DecoderFactory()).AddVideoDecoder(new MjpegDecoderFactory()).AddVideoDecoder(new H264DecoderFactory()).AddVideoDecoder(new H264AnnexBDecoderFactory()).Build();
            await using RandomAccessStreamByteSource source = new(File.OpenRead(input));
            if (frameLimit.HasValue)
            {
                budget = long.MaxValue;
            }
            MediaBufferAllocator allocator = pooled ? new(budget, MemoryPool<byte>.Shared) : new(budget);
            await using VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), streamIndex);
            await using FileStream? output = destination is null ? null : new(destination, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            await using StreamWriter? writer = outputKind != VideoComparisonOutput.FrameHashes || output is null ? null : new(output);
            ArrayBufferWriter<byte>? wordBuffer = outputKind == VideoComparisonOutput.PlanarWords ? new() : null;
            bool wholeVideoDigest = outputKind == VideoComparisonOutput.NativePixelsMd5;
            using IncrementalHash? hash = wholeVideoDigest ? IncrementalHash.CreateHash(HashAlgorithmName.MD5) :
                writer is null ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            TimeBase? frameHashClock = null;
            int pictures = 0;
            long maximumLiveBufferBytesAtOutput = 0;
            while ((frameLimit is null || pictures < frameLimit.Value) && await session.ReadFrameAsync() is VideoFrame frame)
            {
                using (frame)
                {
                    maximumLiveBufferBytesAtOutput = Math.Max(maximumLiveBufferBytesAtOutput, allocator.AllocatedBytes);
                    MediaTimestamp? timestamp = frame.Timestamp;
                    if (timestamp is null && !allowUnknownPresentationTime)
                    {
                        throw new InvalidDataException("Missing presentation time.");
                    }
                    MediaDuration? duration = frame.Duration;
                    if (duration is null && !allowUnknownDuration)
                    {
                        throw new InvalidDataException("Missing frame duration.");
                    }
                    pictures++;
                    if (outputKind is VideoComparisonOutput.NativePixels or VideoComparisonOutput.PlanarWords && output is not null)
                    {
                        await WritePixelsAsync(frame, output, wordBuffer);
                        continue;
                    }
                    if (hash is null)
                    {
                        continue;
                    }
                    int bytes = AppendVisiblePixels(frame, hash);
                    if (writer is not null)
                    {
                        string digest = Convert.ToHexStringLower(hash.GetHashAndReset());
                        TimeBase clock = timestamp?.TimeBase ?? duration?.TimeBase ?? new(1, 1);
                        string durationField = "N/A";
                        if (duration is MediaDuration length)
                        {
                            long durationTicks = length.Value;
                            if (length.TimeBase != clock)
                            {
                                MediaTimestamp extent = new(length.Value, length.TimeBase);
                                clock = TimeBase.Common(clock, extent.ReduceClock().TimeBase);
                                durationTicks = extent.Rescale(clock, TimestampRounding.TowardZero).Value;
                            }
                            durationField = durationTicks.ToString(CultureInfo.InvariantCulture);
                        }
                        if (frameHashClock != clock)
                        {
                            await writer.WriteLineAsync(FormattableString.Invariant($"#tb 0: {clock.Numerator}/{clock.Denominator}"));
                            frameHashClock = clock;
                        }
                        string timestampField = "N/A";
                        if (timestamp is MediaTimestamp presentation)
                        {
                            long timestampTicks = presentation.TimeBase == clock
                                ? presentation.Value : presentation.Rescale(clock, TimestampRounding.TowardZero).Value;
                            timestampField = timestampTicks.ToString(CultureInfo.InvariantCulture);
                        }
                        await writer.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                            $"0, {timestampField}, {timestampField}, {durationField}, {bytes}, {digest}"));
                    }
                }
            }
            await session.DisposeAsync();
            if (frameLimit is int expected && pictures != expected)
            {
                throw new InvalidDataException($"Decoded {pictures} pictures before reaching the requested {expected}.");
            }
            if (pictures == 0 || session.AllocatedBufferBytes != 0 || allocator.AllocatedBytes != 0)
            {
                throw new InvalidDataException("Empty decode or retained frame storage.");
            }
            if (writer is not null)
            {
                await writer.FlushAsync();
            }
            else if (output is not null)
            {
                if (wholeVideoDigest && hash is not null)
                {
                    string digest = Convert.ToHexStringLower(hash.GetHashAndReset());
                    await output.WriteAsync(Encoding.ASCII.GetBytes(digest + "\n"));
                }
                await output.FlushAsync();
            }
            watch.Stop();
            cpu = process.TotalProcessorTime - cpu;
            allocated = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            string eof = frameLimit.HasValue ? "false" : "true";
            await Console.Out.WriteLineAsync(FormattableString.Invariant(
                $"pictures={pictures}; eof={eof}; retained_bytes=0; elapsed-ms={watch.Elapsed.TotalMilliseconds:F3}; cpu-ms={cpu.TotalMilliseconds:F3}; allocated-bytes={allocated}; peak-rss-bytes={process.PeakWorkingSet64}; live-buffer-bytes-at-output-max={maximumLiveBufferBytesAtOutput}"));
        }

        private static int AppendVisiblePixels(VideoFrame frame, IncrementalHash hash)
        {
            int bytes = 0;
            for (int index = 0; index < frame.Planes.Count; index++)
            {
                PlaneLayout plane = frame.Planes[index];
                int planeBytes = checked(plane.RowBytes * plane.Height);
                if (plane.RowBytes == plane.Stride)
                {
                    hash.AppendData(frame.Data.Span.Slice(plane.Offset, planeBytes));
                }
                else
                {
                    for (int row = 0; row < plane.Height; row++)
                    {
                        hash.AppendData(frame.GetRow(index, row));
                    }
                }
                bytes = checked(bytes + planeBytes);
            }
            return bytes;
        }

        private static async ValueTask WritePixelsAsync(VideoFrame frame, FileStream output, ArrayBufferWriter<byte>? wordBuffer)
        {
            VideoPixelFormat pixels = frame.Format.PixelFormat;
            if (wordBuffer is not null && pixels is not PlanarVideoPixelFormat)
            {
                throw new NotSupportedException("Word output requires planar integer color samples.");
            }
            for (int index = 0; index < frame.Planes.Count; index++)
            {
                PlaneLayout plane = frame.Planes[index];
                if (wordBuffer is not null && pixels.Planes[index].BytesPerElement == 1)
                {
                    int length = checked(plane.RowBytes * sizeof(ushort));
                    Memory<byte> widened = wordBuffer.GetMemory(length)[..length];
                    for (int row = 0; row < plane.Height; row++)
                    {
                        WidenToWords(frame.GetRow(index, row), widened.Span);
                        await output.WriteAsync(widened);
                    }
                    continue;
                }
                if (plane.RowBytes == plane.Stride)
                {
                    await output.WriteAsync(frame.Data.Slice(plane.Offset, checked(plane.RowBytes * plane.Height)));
                    continue;
                }
                for (int row = 0; row < plane.Height; row++)
                {
                    int offset = checked(plane.Offset + row * plane.Stride);
                    await output.WriteAsync(frame.Data.Slice(offset, plane.RowBytes));
                }
            }
        }

        private static void WidenToWords(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            Span<ushort> words = MemoryMarshal.Cast<byte, ushort>(destination);
            for (int sample = 0; sample < source.Length; sample++)
            {
                words[sample] = source[sample];
            }
        }
    }
}
