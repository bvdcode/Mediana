// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.Lagarith;
using Mediana.Containers.Avi;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    internal static class LagarithTestInput
    {
        private static readonly TimeBase Clock = new(1, 5);

        internal static async Task VerifyAsync(string directory, string variant)
        {
            (VideoPixelFormat Pixels, string[] Hashes) fixture = variant switch
            {
                "alpha" => (VideoPixelFormat.GbraP8, [
                    "4AC4759B517BBB8E3BDDAC9A4C7846B33D7CDCFB5D08D419811C73DE53ADE8AD",
                    "B9E1045DF27824E81EDF0BA577F012577CAF85537787B489634D936F05549403",
                    "3F955F767616FE2E82C2C4386DC90709D6654F7DE03333F7E4F717ACB93001AF"
                ]),
                "yuy2" => (VideoPixelFormat.Yuv422P8, [
                    "E30635CC7C56F7A91463EFB0524D7DFB1D65B08F4AF162FDF1D3A5CB0D7586BB",
                    "FF5316DA4DE3DC915A186964A8DFF7E31305A26680ED8FB3961D6BA539357C0D",
                    "755ECBF326071BC3BBB1F7D55A7342B317FC2DEB157EFF25ACC7C74CDFF152DE"
                ]),
                "yv12" or "yv12-runs" => (VideoPixelFormat.Yuv420P8, [
                    "FDBE8DA10597E9B0FF4305386C4A51E35751746EB75CA4EB85942357818A5AAA",
                    "A00C46AB53714AD6C7DB2659556C11E7A3824F9C34ED3CFB75344123311C021B",
                    "5EB39F4C2C81C98D5899B77C0FE89BABD801BC7B4F424CAB7D251FAC7A726897"
                ]),
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            };
            MediaEngine engine = new MediaEngineBuilder().AddContainer(new AviReaderFactory())
                .AddVideoDecoder(new LagarithDecoderFactory()).Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(directory, $"lagarith-{variant}.avi")));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                if (!session.CanSeek || session.Stream.CodecId != "lagarith")
                {
                    throw new InvalidOperationException("The Lagarith AVI track must provide indexed access.");
                }
                for (int index = 0; index < fixture.Hashes.Length; index++)
                {
                    await VerifyFrameAsync(index);
                }
                if (await session.ReadFrameAsync() is VideoFrame extra)
                {
                    extra.Dispose();
                    throw new InvalidOperationException("Unexpected Lagarith picture after the end of the stream.");
                }
                await session.SeekAsync(new(2, Clock));
                await VerifyFrameAsync(2);
                await session.SeekAsync(new(0, Clock));
                await VerifyFrameAsync(0);

                async Task VerifyFrameAsync(int index)
                {
                    using VideoFrame frame = await session.ReadFrameAsync() ??
                        throw new InvalidDataException("A Lagarith picture is missing.");
                    if (frame.Format.Width != 18 || frame.Format.Height != 12 || frame.Format.PixelFormat != fixture.Pixels ||
                        frame.Timestamp != new MediaTimestamp(index, Clock) || frame.Duration != new MediaDuration(1, Clock) ||
                        Convert.ToHexString(SHA256.HashData(frame.Data.Span)) != fixture.Hashes[index])
                    {
                        throw new InvalidDataException($"Lagarith {variant} picture {index} differs from the reference.");
                    }
                }
            }
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The Lagarith session retained picture storage.");
            }
        }
    }
}
