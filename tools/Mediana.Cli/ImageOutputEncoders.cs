// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using static Mediana.ImageEncoders;
using Mediana.Codecs.Webp;

namespace Mediana.Cli
{
    internal static class ImageOutputEncoders
    {
        private static readonly IReadOnlyDictionary<string, Func<ImageOutputSettings, IImageEncoder>> Encoders = new Dictionary<string, Func<ImageOutputSettings, IImageEncoder>>(StringComparer.OrdinalIgnoreCase)
        {
            [".png"] = Png,
            [".jpg"] = Jpeg,
            [".jpeg"] = Jpeg,
            [".webp"] = settings => new WebpImageEncoder(Webp(settings))
        };

        private static readonly IReadOnlyDictionary<string, Func<ImageOutputSettings, IImageSequenceEncoder>> Sequences =
            new Dictionary<string, Func<ImageOutputSettings, IImageSequenceEncoder>>(StringComparer.OrdinalIgnoreCase)
            {
                [".webp"] = settings => new WebpImageSequenceEncoder(Webp(settings))
            };

        internal static IImageEncoder ForPath(string path, ImageOutputSettings? settings = null) =>
            Encoders.TryGetValue(Path.GetExtension(path), out Func<ImageOutputSettings, IImageEncoder>? create)
                ? create(settings ?? new()) : throw new NotSupportedException("Image output requires a registered extension: .png, .jpg, .jpeg or .webp.");

        internal static IImageSequenceEncoder SequenceForPath(string path, ImageOutputSettings settings) =>
            Sequences.TryGetValue(Path.GetExtension(path), out Func<ImageOutputSettings, IImageSequenceEncoder>? create)
                ? create(settings) : throw new NotSupportedException("Animated image output requires a registered sequence encoder: .webp.");
    }
}
