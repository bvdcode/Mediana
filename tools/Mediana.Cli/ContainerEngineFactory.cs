// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Mp4;
using Microsoft.Extensions.Logging;

namespace Mediana.Cli
{
    internal static class ContainerEngineFactory
    {
        public static MediaEngineBuilder CreateVideoBuilder(ILogger logger, Mp4TimestampMode timestampMode = Mp4TimestampMode.Media)
        {
            ArgumentNullException.ThrowIfNull(logger);
            Action<string> warningHandler = message => logger.LogWarning("{Warning}", message);
            return new MediaCatalog(warningHandler).AddVideoDecoders(CreateBuilder(timestampMode));
        }

        public static MediaEngineBuilder CreateBuilder(Mp4TimestampMode timestampMode = Mp4TimestampMode.Media) =>
            new MediaCatalog(LogContainerWarning, timestampMode).AddContainers(new());

        internal static void LogContainerWarning(string message)
        {
            if (ConsoleAppFramework.ConsoleApp.ServiceProvider?.GetService(typeof(ILogger)) is ILogger logger)
            {
                logger.LogWarning("{Warning}", message);
            }
        }
    }
}
