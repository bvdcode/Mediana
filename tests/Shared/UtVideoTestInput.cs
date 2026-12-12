// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.UtVideo;
using Mediana.Containers.Avi;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    internal static class UtVideoTestInput
    {
        private static readonly TimeBase Clock = new(1, 5);

        internal static async Task VerifyAsync(string directory, bool alpha)
        {
            (string, VideoPixelFormat, int, int, string[]) fixture = alpha
                ? ("alpha", VideoPixelFormat.GbraP8, 32, 24, [
                    "521A8D6F9FAECADB4243A35CC5C0F80130AEB2B1A104D9EDF79A0DFE01BE7955",
                    "3A1CD1432132424B54F90EE7456218AAA6B667FCEC31D2B2D22391E1152DECC5",
                    "5B6C108B23090105F7F3878CD5E32D356C0817B1D6E8CA47EF1EE0732BC3050B"])
                : ("median", VideoPixelFormat.Yuv420P8, 34, 26, [
                    "DBB6F46D04429EE53E9322A733F3F04864C429F7340AC427FEC64D92F5391422",
                    "DBB6F46D04429EE53E9322A733F3F04864C429F7340AC427FEC64D92F5391422",
                    "7C6702145F2219B0B7CDAC5B97FD2534FC3B90FA955C266F659661768A4FA60A"]);
            (string variant, VideoPixelFormat pixels, int width, int height, string[] hashes) = fixture;
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new UtVideoDecoderFactory()).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(directory, $"utvideo-{variant}.avi")));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                if (!session.CanSeek || session.Stream.CodecId != "utvideo")
                {
                    throw new InvalidOperationException("The Ut Video AVI track must provide indexed access.");
                }
                for (int index = 0; index < hashes.Length; index++)
                {
                    await VerifyFrameAsync(index);
                }
                if (await session.ReadFrameAsync() is VideoFrame extra)
                {
                    extra.Dispose();
                    throw new InvalidOperationException("Unexpected Ut Video picture after the end of the stream.");
                }
                await session.SeekAsync(new(2, Clock));
                await VerifyFrameAsync(2);
                await session.SeekAsync(new(0, Clock));
                await VerifyFrameAsync(0);

                async Task VerifyFrameAsync(int index)
                {
                    using VideoFrame frame = await session.ReadFrameAsync() ??
                        throw new InvalidDataException("An Ut Video picture is missing.");
                    if (frame.Format.Width != width || frame.Format.Height != height || frame.Format.PixelFormat != pixels ||
                        frame.Timestamp != new MediaTimestamp(index, Clock) || frame.Duration != new MediaDuration(1, Clock) ||
                        Convert.ToHexString(SHA256.HashData(frame.Data.Span)) != hashes[index])
                    {
                        throw new InvalidDataException($"Ut Video {variant} picture {index} differs from the reference.");
                    }
                }
            }
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The Ut Video session retained picture storage.");
            }
        }
    }
}
