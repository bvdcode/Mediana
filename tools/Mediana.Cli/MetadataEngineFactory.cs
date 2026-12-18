// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Cli
{
    internal static class MetadataEngineFactory
    {
        public static MediaEngine Create() => new MediaCatalog(ContainerEngineFactory.LogContainerWarning)
            .AddMetadata(ImageEngineFactory.AddDecoders(ContainerEngineFactory.CreateBuilder())).Build();
    }
}
