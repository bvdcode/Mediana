// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Microsoft.Extensions.Logging;
using Mediana.Codecs.Av1;
using Mediana.Codecs.H264;
using Mediana.Codecs.Hevc;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.ProRes;
using Mediana.Codecs.Vc3;
using Mediana.Codecs.Dv;
using Mediana.Codecs.Ffv1;
using Mediana.Codecs.HuffYuv;
using Mediana.Codecs.Lagarith;
using Mediana.Codecs.UtVideo;
using Mediana.Codecs.Vp8;
using Mediana.Codecs.Vp9;
using Mediana.Codecs.Theora;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Mpeg4Visual;
using Mediana.Containers.Aiff;
using Mediana.Containers.Ac3;
using Mediana.Containers.Adts;
using Mediana.Containers.Av1;
using Mediana.Containers.Asf;
using Mediana.Containers.Avi;
using Mediana.Containers.Flac;
using Mediana.Containers.Ivf;
using Mediana.Containers.Vc3;
using Mediana.Containers.Mp3;
using Mediana.Containers.Mp4;
using Mediana.Containers.Matroska;
using Mediana.Containers.MpegTs;
using Mediana.Containers.Mxf;
using Mediana.Containers.Ogg;
using Mediana.Containers.Wave;
using Mediana.Containers.G729;
using Mediana.Core;
using Mediana.Formats.Video;

namespace Mediana.Cli
{
    internal static class ContainerEngineFactory
    {
        public static MediaEngineBuilder CreateVideoBuilder(ILogger logger, Mp4TimestampMode timestampMode = Mp4TimestampMode.Media)
        {
            ArgumentNullException.ThrowIfNull(logger);
            Action<string> warningHandler = message => logger.LogWarning("{Warning}", message);
            return CreateBuilder(timestampMode)
                .AddVideoDecoder(new H264DecoderFactory(null, warningHandler))
                .AddVideoDecoder(new H264AnnexBDecoderFactory(null, warningHandler))
                .AddVideoDecoder(new HevcDecoderFactory(new()
                {
                    ValidationMode = MediaValidationMode.Compatible,
                    WarningHandler = warningHandler
                }))
                .AddVideoDecoder(new ProResDecoderFactory(null, warningHandler))
                .AddVideoDecoder(new Vc3DecoderFactory())
                .AddVideoDecoder(new DvDecoderFactory())
                .AddVideoDecoder(new Ffv1DecoderFactory())
                .AddVideoDecoder(new HuffYuvDecoderFactory())
                .AddVideoDecoder(new FfvHuffDecoderFactory())
                .AddVideoDecoder(new LagarithDecoderFactory())
                .AddVideoDecoder(new UtVideoDecoderFactory())
                .AddVideoDecoder(new MjpegDecoderFactory(warningHandler: warningHandler))
                .AddVideoDecoder(new Vp8DecoderFactory())
                .AddVideoDecoder(new Vp9DecoderFactory())
                .AddVideoDecoder(new Mpeg1DecoderFactory())
                .AddVideoDecoder(new Mpeg2DecoderFactory())
                .AddVideoDecoder(new Mpeg4DecoderFactory(warningHandler))
                .AddVideoDecoder(new MicrosoftMpeg4DecoderFactory(MicrosoftMpeg4Configuration.Version3CodecId))
                .AddVideoDecoder(new MicrosoftMpeg4DecoderFactory(MicrosoftMpeg4Configuration.Wmv2CodecId))
                .AddVideoDecoder(new TheoraDecoderFactory())
                .AddVideoDecoder(new Av1DecoderFactory());
        }

        public static MediaEngineBuilder CreateBuilder(Mp4TimestampMode timestampMode = Mp4TimestampMode.Media) => new MediaEngineBuilder()
            .AddContainer(new AdtsReaderFactory())
            .AddContainer(new Ac3ReaderFactory())
            .AddContainer(new Mp2ElementaryReaderFactory())
            .AddContainer(new Mp3ReaderFactory())
            .AddContainer(new FlacReaderFactory())
            .AddContainer(new WaveReaderFactory())
            .AddContainer(new G729BitReaderFactory())
            .AddContainer(new AiffReaderFactory())
            .AddContainer(new MatroskaReaderFactory(new()
            {
                WarningHandler = LogContainerWarning
            }))
            .AddContainer(new AviReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = LogContainerWarning
            }))
            .AddContainer(new MxfReaderFactory())
            .AddContainer(new MpegTsReaderFactory())
            .AddContainer(new MpegPsReaderFactory())
            .AddContainer(new Mpeg1ElementaryReaderFactory())
            .AddContainer(new Mpeg2ElementaryReaderFactory())
            .AddContainer(new H264ElementaryReaderFactory())
            .AddContainer(new HevcElementaryReaderFactory())
            .AddContainer(new Av1AnnexBReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = LogContainerWarning
            }))
            .AddContainer(new Av1ObuReaderFactory())
            .AddContainer(new IvfReaderFactory())
            .AddContainer(new Vc3ReaderFactory())
            .AddContainer(new AsfReaderFactory())
            .AddContainer(new OggReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = LogContainerWarning
            }))
            .AddContainer(new Mp4ReaderFactory(new Mp4ReadOptions { TimestampMode = timestampMode, WarningHandler = LogContainerWarning }));

        internal static void LogContainerWarning(string message)
        {
            if (ConsoleAppFramework.ConsoleApp.ServiceProvider?.GetService(typeof(ILogger)) is ILogger logger)
            {
                logger.LogWarning("{Warning}", message);
            }
        }
    }
}
