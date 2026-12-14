// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.Ac3;
using Mediana.Codecs.Mp2;
using Mediana.Codecs.Mp3;
using Mediana.Codecs.Opus;
using Mediana.Codecs.Vorbis;
using Mediana.Codecs.Flac;
using Mediana.Codecs.Alac;
using Mediana.Codecs.Dts;
using Mediana.Codecs.Pcm;
using Mediana.Codecs.G722;
using Mediana.Codecs.G726;
using Mediana.Codecs.G729;
using Mediana.Containers.Mp4;
using Mediana.Core;
using Mediana.Formats.Audio;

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

        public static MediaEngineBuilder AddDecoders(MediaEngineBuilder builder) => builder
            .AddAudioDecoder(new FlacDecoderFactory())
            .AddAudioDecoder(new AlacDecoderFactory())
            .AddAudioDecoder(new DtsDecoderFactory())
            .AddAudioDecoder(new PcmDecoderFactory())
            .AddAudioDecoder(new AiffPcmDecoderFactory())
            .AddAudioDecoder(new AiffIma4Codec())
            .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.ALaw))
            .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.MuLaw))
            .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.ImaAdpcm))
            .AddAudioDecoder(new WaveCompressedAudioCodec(WaveCompressedAudioEncoding.MicrosoftAdpcm))
            .AddAudioDecoder(new G722DecoderFactory())
            .AddAudioDecoder(new G726DecoderFactory())
            .AddAudioDecoder(new G729DecoderFactory())
            .AddAudioDecoder(new AacDecoderFactory(MediaValidationMode.Compatible, ContainerEngineFactory.LogContainerWarning))
            .AddAudioDecoder(new Ac3DecoderFactory())
            .AddAudioDecoder(new Eac3DecoderFactory())
            .AddAudioDecoder(new Mp2DecoderFactory())
            .AddAudioDecoder(new Mp3DecoderFactory())
            .AddAudioDecoder(new OpusDecoderFactory())
            .AddAudioDecoder(new VorbisDecoderFactory());
    }
}
