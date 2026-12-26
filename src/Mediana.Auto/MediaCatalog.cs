// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Aac;
using Mediana.Codecs.H264;
using Mediana.Codecs.Hevc;
using Mediana.Codecs.Jpeg;
using Mediana.Codecs.Mpeg4Visual;
using Mediana.Codecs.Pcm;
using Mediana.Codecs.ProRes;
using Mediana.Containers.Av1;
using Mediana.Containers.Avi;
using Mediana.Containers.Matroska;
using Mediana.Containers.Mp4;
using Mediana.Containers.Ogg;
using Mediana.Core;
using Mediana.Formats.Audio;
using Mediana.Formats.Video;

namespace Mediana
{
    internal partial class MediaCatalog(Action<string>? warningHandler = null,
        Mp4TimestampMode timestampMode = Mp4TimestampMode.Media, bool stillImagesOnly = false, bool probeMovieTimeline = false)
    {
        private static readonly Lazy<MediaEngine> DefaultProbe = new(() => CreateProbe(null));
        private static readonly Lazy<MediaEngine> DefaultPreview = new(() => CreatePreview(null));
        private static readonly Lazy<MediaEngine> DefaultStreaming = new(() => CreateStreaming(null));

        internal static MediaEngine Probe(Action<string>? warning) =>
            warning is null ? DefaultProbe.Value : CreateProbe(warning);

        internal static MediaEngine Preview(Action<string>? warning) =>
            warning is null ? DefaultPreview.Value : CreatePreview(warning);

        internal static MediaEngine Streaming(Action<string>? warning) =>
            warning is null ? DefaultStreaming.Value : CreateStreaming(warning);

        private static MediaEngine CreateProbe(Action<string>? warning)
        {
            MediaCatalog catalog = new(warning, probeMovieTimeline: true);
            MediaEngineBuilder builder = new();
            catalog.AddContainers(builder);
            catalog.AddVisuals(builder);
            catalog.AddMetadata(builder);
            return builder.Build();
        }

        private static MediaEngine CreatePreview(Action<string>? warning)
        {
            MediaCatalog catalog = new(warning, Mp4TimestampMode.LinearMovie);
            MediaEngineBuilder builder = new();
            catalog.AddContainers(builder);
            catalog.AddVideoDecoders(builder);
            catalog.AddVisuals(builder);
            return builder.Build();
        }

        private static MediaEngine CreateStreaming(Action<string>? warning)
        {
            MediaCatalog catalog = new(warning, Mp4TimestampMode.LinearMovie);
            MediaEngineBuilder builder = catalog.CreateDecoderBuilder();
            catalog.AddContainers(builder);
            return builder.Build();
        }

        internal MediaEngineBuilder CreateDecoderBuilder()
        {
            MediaEngineBuilder builder = new();
            AddAudioDecoders(builder);
            AddVideoDecoders(builder);
            return builder;
        }

        [CatalogProvider]
        private Mp4ReaderFactory Mp4 => new(new Mp4ReadOptions
        {
            TimestampMode = timestampMode,
            ProbeMovieTimeline = probeMovieTimeline,
            WarningHandler = warningHandler
        });
        [CatalogProvider]
        private MatroskaReaderFactory Matroska => new(new() { WarningHandler = warningHandler });
        [CatalogProvider]
        private AviReaderFactory Avi => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });
        [CatalogProvider]
        private Av1AnnexBReaderFactory Av1 => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });
        [CatalogProvider]
        private OggReaderFactory Ogg => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });

        [CatalogProvider]
        private H264DecoderFactory Avc => new(null, warningHandler);
        [CatalogProvider]
        private H264AnnexBDecoderFactory AnnexB => new(null, warningHandler);
        [CatalogProvider]
        private HevcDecoderFactory Hevc => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });
        [CatalogProvider]
        private ProResDecoderFactory ProRes => new(null, warningHandler);
        [CatalogProvider]
        private MjpegDecoderFactory Mjpeg => new(warningHandler: warningHandler);
        [CatalogProvider]
        private Mpeg4DecoderFactory Mpeg4 => new(warningHandler);
        [CatalogProvider]
        private AacDecoderFactory Aac => new(MediaValidationMode.Compatible, warningHandler);
        [CatalogProvider]
        private HevcStreamMetadataReader HevcMetadata => new(MediaValidationMode.Compatible, warningHandler);
        [CatalogProvider]
        private H264StreamMetadataReader AvcMetadata => new(new() { WarningHandler = warningHandler });

        [CatalogProvider]
        private static MicrosoftMpeg4DecoderFactory[] MicrosoftVideo =>
            [new(MicrosoftMpeg4Configuration.Version3CodecId), new(MicrosoftMpeg4Configuration.Wmv2CodecId)];
        [CatalogProvider]
        private static MicrosoftMpeg4StreamMetadataReader[] MicrosoftMetadata =>
            [new(MicrosoftMpeg4Configuration.Version3CodecId), new(MicrosoftMpeg4Configuration.Wmv2CodecId)];
        [CatalogProvider]
        private static WaveCompressedAudioCodec[] Wave =>
        [
            new(WaveCompressedAudioEncoding.ALaw), new(WaveCompressedAudioEncoding.MuLaw),
            new(WaveCompressedAudioEncoding.ImaAdpcm), new(WaveCompressedAudioEncoding.MicrosoftAdpcm)
        ];
    }
}
