// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Cli
{
    internal static class MetadataEngineFactory
    {
        public static MediaEngine Create() => MediaCatalog.Probe(ContainerEngineFactory.LogContainerWarning);
    }
}
