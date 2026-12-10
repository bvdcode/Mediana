// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Images.Heif;
using Mediana.Core.Video;

namespace Mediana.MediaComparison
{
    internal static class HeifDecodeApplication
    {
        public static async Task<int> RunAsync(string[] args)
        {
            if (args.Length != 2 && args.Length != 3)
            {
                await Console.Error.WriteLineAsync("Usage: heif-decode input.heic|input.avif output.rgba [nearest|bilinear|bicubic|lanczos3]");
                return 1;
            }
            string name = args.Length == 3 ? args[2] : "bilinear";
            ChromaUpsamplingFilter filter = name switch
            {
                "nearest" => ChromaUpsamplingFilter.NearestNeighbor,
                "bilinear" => ChromaUpsamplingFilter.Bilinear,
                "bicubic" => ChromaUpsamplingFilter.Bicubic,
                "lanczos3" => ChromaUpsamplingFilter.Lanczos3,
                _ => throw new ArgumentException("Unknown chroma reconstruction filter.", nameof(args))
            };
            await using FileStream input = File.OpenRead(args[0]);
            AvifImageDecoder avif = new(SampleAspectRatio.Square, new(filter));
            byte[] prefix = new byte[(int)Math.Min(input.Length, avif.ProbeLength)];
            await input.ReadExactlyAsync(prefix);
            input.Position = 0;
            if (avif.CanDecode(prefix, input.Length))
            {
                byte[] bytes = new byte[checked((int)input.Length)];
                await input.ReadExactlyAsync(bytes);
                using VideoFrame frame = await avif.DecodeAsync(bytes, new(), new(long.MaxValue));
                await WriteResultAsync(args[1], frame.Data, frame.Format.Width, frame.Format.Height, name);
                return 0;
            }
            HeicDocument document = await HeicDocument.LoadAsync(input, new(filter));
            RgbaImage image = await document.DecodePrimaryAsync();
            await WriteResultAsync(args[1], image.Pixels, image.Width, image.Height, name);
            return 0;
        }

        private static async Task WriteResultAsync(string path, ReadOnlyMemory<byte> pixels, int width, int height, string filter)
        {
            await using FileStream output = new(path, FileMode.CreateNew, FileAccess.Write);
            await output.WriteAsync(pixels);
            await output.FlushAsync();
            await Console.Out.WriteLineAsync($"{width}x{height}; source-color RGBA8; chroma {filter}; {pixels.Length} bytes.");
        }
    }
}
