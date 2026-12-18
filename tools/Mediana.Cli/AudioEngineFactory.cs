// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Containers.Mp4;
using Microsoft.Extensions.Logging;

namespace Mediana.Cli
{
    internal static class AudioEngineFactory
    {
        internal static AacEncoderFactory CreateAacEncoder(int bitRate, ILogger logger) => new(new()
        {
            BitRate = bitRate,
            ClampBitRateToMaximum = true,
            WarningHandler = message => logger.LogWarning("{Warning}", message)
        });

        public static MediaEngine Create(Mp4TimestampMode timestampMode = Mp4TimestampMode.Media) => CreateBuilder(timestampMode).Build();

        public static MediaEngineBuilder CreateBuilder(Mp4TimestampMode timestampMode = Mp4TimestampMode.Media) => AddDecoders(ContainerEngineFactory.CreateBuilder(timestampMode));

        public static MediaEngineBuilder AddDecoders(MediaEngineBuilder builder) =>
            new MediaCatalog(ContainerEngineFactory.LogContainerWarning).AddAudioDecoders(builder);
    }
}
