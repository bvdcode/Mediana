// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Logging;

namespace Mediana.Cli
{
    internal static class ImageEngineFactory
    {
        public static MediaEngine CreateVisual(ILogger logger) => AddDecoders(ContainerEngineFactory.CreateVideoBuilder(logger, Mediana.Containers.Mp4.Mp4TimestampMode.LinearMovie)).Build();

        public static MediaEngine Create() => AddDecoders(new MediaEngineBuilder()).Build();

        internal static MediaEngineBuilder AddDecoders(MediaEngineBuilder builder) => new MediaCatalog().AddVisuals(builder);

        internal static MediaEngineBuilder AddStillImageDecoders(MediaEngineBuilder builder) =>
            new MediaCatalog(stillImagesOnly: true).AddVisuals(builder);
    }
}
