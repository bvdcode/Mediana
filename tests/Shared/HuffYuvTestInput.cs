// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.HuffYuv;
using Mediana.Containers.Avi;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    internal static class HuffYuvTestInput
    {
        private static readonly TimeBase Clock = new(1, 5);

        internal static async Task VerifyAsync(string root, string variant)
        {
            string[] expected = variant switch
            {
                "median" => [
                    "0D7AB8802D5C93286C5D8F7224268B96F68ABF85C153FDE9C9F68FEA389A9125",
                    "0D7AB8802D5C93286C5D8F7224268B96F68ABF85C153FDE9C9F68FEA389A9125",
                    "CF0FE25C3349CB7BBABF8B7A9D0AC8FD53727B7D09495FA23946FD2422DF10F6"],
                "rgb" => [
                    "D5A25730825423E4AEC7729E6670DB04E0F9E0617B84E483628BC40FCE97B1CD",
                    "A1A5407E5C472E563538B71EBD549FF45D3CCBAE81FA5FF367AD77335E08F1C4",
                    "FF79243A85C2CC222D940C90D4F77FC06AAD5234DABBC40E7277B43DE487B890"],
                "alpha" => [
                    "AD23A650C091078187D3000F90804FE3D9A5FF71DBC60B37BEA08BA8786E693D",
                    "03323EF15E06B553E03BA8C7FC407CC8F55287FB0FD7FB4D71302E8FBACF299C",
                    "501B7928CD1800CE343921DC86CC2219A9132D5386910F9EAEB0346720A559F7"],
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            };
            VideoPixelFormat pixels = variant == "median" ? VideoPixelFormat.Yuv422P8 : VideoPixelFormat.Rgba32;
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new HuffYuvDecoderFactory()).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            string path = Path.Combine(root, $"huffyuv-{variant}.avi");
            await using RandomAccessStreamByteSource source = new(File.OpenRead(path));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                if (!session.CanSeek || session.Stream.CodecId != "huffyuv")
                {
                    throw new InvalidOperationException("The AVI HuffYUV track needs indexed frame access.");
                }
                for (int i = 0; i < expected.Length; i++)
                {
                    await VerifyFrameAsync(session, expected[i], pixels, i);
                }
                if (await session.ReadFrameAsync() is VideoFrame extra)
                {
                    extra.Dispose();
                    throw new InvalidOperationException("The HuffYUV stream has an unexpected extra frame.");
                }
                foreach (int index in new[] { 2, 0, 1 })
                {
                    await session.SeekAsync(new(index, Clock));
                    await VerifyFrameAsync(session, expected[index], pixels, index);
                }
            }
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The HuffYUV session retained media buffers.");
            }
        }

        private static async Task VerifyFrameAsync(VideoSession session, string expected, VideoPixelFormat pixels, int index)
        {
            using VideoFrame frame = await session.ReadFrameAsync() ?? throw new InvalidDataException("The HuffYUV frame is missing.");
            if (frame.Format.Width != 32 || frame.Format.Height != 24 || frame.Format.PixelFormat != pixels ||
                frame.Timestamp != new MediaTimestamp(index, Clock) || frame.Duration != new MediaDuration(1, Clock) ||
                Convert.ToHexString(SHA256.HashData(frame.Data.Span)) != expected)
            {
                throw new InvalidDataException($"HuffYUV picture {index} differs from the reference.");
            }
        }
    }
}
