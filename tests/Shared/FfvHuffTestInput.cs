// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Security.Cryptography;
using Mediana.Codecs.HuffYuv;
using Mediana.Containers.Avi;
using Mediana.Containers.Matroska;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Tests
{
    internal static class FfvHuffTestInput
    {
        private static readonly TimeBase Clock = new(1, 5);

        internal static IReadOnlyList<string> Variants { get; } = ["rgb24", "yuv420p", "yuv420p-field-plane",
            "yuv420p-field-median", "yuv422p10le-field-median", "yuv410p", "yuva420p10le", "gbrap-alpha", "gray16le", "wide", "planar"];

        internal static async Task VerifyAsync(string root, string variant)
        {
            (VideoPixelFormat format, string[] digests) = Expected(variant);
            string extension = variant == "planar" ? ".mkv" : ".avi";
            MediaEngine engine = new MediaEngineBuilder()
                .AddContainer(new AviReaderFactory())
                .AddContainer(new MatroskaReaderFactory())
                .AddVideoDecoder(new FfvHuffDecoderFactory())
                .Build();
            MediaBufferAllocator allocator = new(1024 * 1024);
            await using RandomAccessStreamByteSource source = new(File.OpenRead(Path.Combine(root, $"ffvhuff-{variant}{extension}")));
            await using (VideoSession session = await engine.OpenVideoAsync(source, allocator, new(), 0))
            {
                if (!session.CanSeek || session.Stream.CodecId != FfvHuffConfiguration.CodecId)
                {
                    throw new InvalidOperationException("The FFVHUFF track needs indexed frame access.");
                }
                for (int index = 0; index < digests.Length; index++)
                {
                    await VerifyFrameAsync(session, format, digests[index], index);
                }
                if (await session.ReadFrameAsync() is VideoFrame extra)
                {
                    extra.Dispose();
                    throw new InvalidOperationException("The FFVHUFF stream has an unexpected extra frame.");
                }
                foreach (int index in new[] { 2, 0, 1 })
                {
                    await session.SeekAsync(new(index, Clock));
                    await VerifyFrameAsync(session, format, digests[index], index);
                }
            }
            if (allocator.AllocatedBytes != 0)
            {
                throw new InvalidOperationException("The FFVHUFF session retained media buffers.");
            }
        }

        private static async Task VerifyFrameAsync(VideoSession session, VideoPixelFormat format, string digest, int index)
        {
            using VideoFrame frame = await session.ReadFrameAsync() ??
                throw new InvalidDataException("The FFVHUFF frame is missing.");
            if (frame.Format.Width != 32 || frame.Format.Height != 24 || frame.Format.PixelFormat != format ||
                frame.Timestamp != new MediaTimestamp(index, Clock) ||
                frame.Duration is not MediaDuration duration || new MediaTimestamp(duration.Value, duration.TimeBase) != new MediaTimestamp(1, Clock) ||
                Convert.ToHexString(SHA256.HashData(frame.Data.Span)) != digest)
            {
                throw new InvalidDataException($"FFVHUFF picture {index} differs from the reference.");
            }
        }

        private static (VideoPixelFormat, string[]) Expected(string variant) => variant switch
        {
            "rgb24" => (VideoPixelFormat.Rgba32, [
                "B6FBB2B0CD20B13D87EB009D5503C4DA8ED1FC075C832ED9351CF5ACA2B8560E",
                "B6FBB2B0CD20B13D87EB009D5503C4DA8ED1FC075C832ED9351CF5ACA2B8560E",
                "3014F9D25D9F174C9DBECB0E79064D0C228390CB5CD8447DDBB31001A3FC4E08"]),
            "yuv420p" or "yuv420p-field-plane" or "yuv420p-field-median" => (VideoPixelFormat.Yuv420P8, [
                "0E384F9AB1D48232F94736FF00D0D505FAFC5895A0F761523A6772E2964163A7",
                "0E384F9AB1D48232F94736FF00D0D505FAFC5895A0F761523A6772E2964163A7",
                "28F26B4447B766ADFBA98A6C016263EF01FFBDEDABE7C10B8EEC1B78136B88F4"]),
            "yuv422p10le-field-median" => (VideoPixelFormat.Yuv422P10, [
                "165DFD447105E852D5F16EE20D04E1907A734D5CED6414D9BCC18EBD6A70F7B9",
                "165DFD447105E852D5F16EE20D04E1907A734D5CED6414D9BCC18EBD6A70F7B9",
                "A07866CA6A6063F9D8973C17BFD8B9682945972C653F7C51C340A2DB53716DB9"]),
            "yuv410p" => (new PlanarVideoPixelFormat("yuv410p8", PlanarColorModel.Yuv, 8, 4, 4), [
                "CF8EB1998F472122D4000B806A888138F3AA83A8BD0598297DA4627E338D65B3",
                "CF8EB1998F472122D4000B806A888138F3AA83A8BD0598297DA4627E338D65B3",
                "CCA5589C2300F35486725C6D4DFC15C3BFE7EB17AB2A7C6568F1D7B05A628D86"]),
            "yuva420p10le" => (new PlanarVideoPixelFormat("yuva420p10", PlanarColorModel.Yuv, 10, 2, 2, 10), [
                "30A4916EFB95047A4B719DADF5914BCBA3FBFEA5B8C4295A847541FCDE2C1BDA",
                "30A4916EFB95047A4B719DADF5914BCBA3FBFEA5B8C4295A847541FCDE2C1BDA",
                "A46B7DB2F6C6B3DB2A4974AE552016444CD24DE7BC3E3A68574A05A96BB296FC"]),
            "gbrap-alpha" => (VideoPixelFormat.GbraP8, [
                "521A8D6F9FAECADB4243A35CC5C0F80130AEB2B1A104D9EDF79A0DFE01BE7955",
                "3A1CD1432132424B54F90EE7456218AAA6B667FCEC31D2B2D22391E1152DECC5",
                "5B6C108B23090105F7F3878CD5E32D356C0817B1D6E8CA47EF1EE0732BC3050B"]),
            "gray16le" => (VideoPixelFormat.Gray16, [
                "B4B64227CEF9C6BD3969C1618126C189A0709E2BA8B59BBEE0880F5DAC25BA7F",
                "B4B64227CEF9C6BD3969C1618126C189A0709E2BA8B59BBEE0880F5DAC25BA7F",
                "F998722D9016EF32BB3BBB81D30C3ACBD0568FC13CF82DDD4E5587E4C2E44450"]),
            "wide" => (VideoPixelFormat.Yuv444P16, [
                "854429E174E7BDCEFDF4473EA9EFDD9A2392F250BF1BB6C1C1D563D6C7F44674",
                "292A96412980AE759722D881EF567541B445D974E3B195DFCCBC43628D787877",
                "355A180C440AAA267F9D2BB9AA14027D55A56D6201414ADECA26489B512717EB"]),
            "planar" => (VideoPixelFormat.Yuv420P10, [
                "49262C1C3A043140FAFD829A74A788463276D05CFF970DEDFD0D083D73E4BC46",
                "49262C1C3A043140FAFD829A74A788463276D05CFF970DEDFD0D083D73E4BC46",
                "B14CD7CA4185BF4ACE6BAE57899F2E897DC2A7F9288FC64A71CE7995A04FD176"]),
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };
    }
}
