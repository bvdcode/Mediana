// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Av1;
using Mediana.Codecs.Dv;
using Mediana.Codecs.Ffv1;
using Mediana.Codecs.HuffYuv;
using Mediana.Codecs.Lagarith;
using Mediana.Codecs.UtVideo;
using Mediana.Codecs.H264;
using Mediana.Codecs.Hevc;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Mpeg2;
using Mediana.Codecs.Mpeg4Visual;
using Mediana.Codecs.ProRes;
using Mediana.Codecs.Vc3;
using Mediana.Codecs.Theora;
using Mediana.Codecs.Vp8;
using Mediana.Codecs.Vp9;
using Mediana.Containers.Asf;
using Mediana.Containers.Avi;
using Mediana.Containers.Av1;
using Mediana.Containers.Ivf;
using Mediana.Containers.Vc3;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Containers.Ogg;
using Mediana.Core;
using Mediana.Formats.Video;

namespace Mediana.OperationComparison
{
    internal static class VideoCorpusEngine
    {
        internal static MediaEngine Create(Av1DecoderOptions? av1 = null) => new MediaEngineBuilder()
            .AddContainer(new Mp4ReaderFactory(new() { TimestampMode = Mp4TimestampMode.LinearMovie }))
            .AddContainer(new MatroskaReaderFactory(new() { WarningHandler = Console.Error.WriteLine }))
            .AddContainer(new AviReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = Console.Error.WriteLine
            }))
            .AddContainer(new AsfReaderFactory())
            .AddContainer(new MpegTsReaderFactory())
            .AddContainer(new MpegPsReaderFactory())
            .AddContainer(new Mpeg1ElementaryReaderFactory())
            .AddContainer(new Mpeg2ElementaryReaderFactory())
            .AddContainer(new H264ElementaryReaderFactory())
            .AddContainer(new HevcElementaryReaderFactory())
            .AddContainer(new Av1AnnexBReaderFactory(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = Console.Error.WriteLine
            }))
            .AddContainer(new Av1ObuReaderFactory())
            .AddContainer(new IvfReaderFactory())
            .AddContainer(new Vc3ReaderFactory(new(25, 1)))
            .AddContainer(new OggReaderFactory())
            .AddVideoDecoder(new H264DecoderFactory())
            .AddVideoDecoder(new H264AnnexBDecoderFactory())
            .AddVideoDecoder(new HevcDecoderFactory(new()
            {
                ValidationMode = MediaValidationMode.Compatible,
                WarningHandler = Console.Error.WriteLine
            }))
            .AddVideoDecoder(new Av1DecoderFactory(av1 ?? new()))
            .AddVideoDecoder(new Vp8DecoderFactory())
            .AddVideoDecoder(new Vp9DecoderFactory())
            .AddVideoDecoder(new Mpeg1DecoderFactory())
            .AddVideoDecoder(new Mpeg2DecoderFactory())
            .AddVideoDecoder(new Mpeg4DecoderFactory(Console.Error.WriteLine))
            .AddVideoDecoder(new MicrosoftMpeg4DecoderFactory(MicrosoftMpeg4Configuration.Version3CodecId))
            .AddVideoDecoder(new MicrosoftMpeg4DecoderFactory(MicrosoftMpeg4Configuration.Wmv2CodecId))
            .AddVideoDecoder(new DvDecoderFactory())
            .AddVideoDecoder(new Ffv1DecoderFactory())
            .AddVideoDecoder(new HuffYuvDecoderFactory())
            .AddVideoDecoder(new FfvHuffDecoderFactory())
            .AddVideoDecoder(new LagarithDecoderFactory())
            .AddVideoDecoder(new UtVideoDecoderFactory())
            .AddVideoDecoder(new ProResDecoderFactory())
            .AddVideoDecoder(new Vc3DecoderFactory())
            .AddVideoDecoder(new TheoraDecoderFactory())
            .AddVideoDecoder(new MjpegDecoderFactory())
            .Build();
    }
}
