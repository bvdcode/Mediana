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
        Mp4TimestampMode timestampMode = Mp4TimestampMode.Media, bool stillImagesOnly = false)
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
            MediaCatalog catalog = new(warning);
            return catalog.AddMetadata(catalog.AddVisuals(catalog.AddContainers(new()))).Build();
        }

        private static MediaEngine CreatePreview(Action<string>? warning)
        {
            MediaCatalog catalog = new(warning, Mp4TimestampMode.LinearMovie);
            return catalog.AddVisuals(catalog.AddVideoDecoders(catalog.AddContainers(new()))).Build();
        }

        private static MediaEngine CreateStreaming(Action<string>? warning)
        {
            MediaCatalog catalog = new(warning, Mp4TimestampMode.LinearMovie);
            return catalog.AddVideoDecoders(catalog.AddAudioDecoders(catalog.AddContainers(new()))).Build();
        }

        private Mp4ReaderFactory Mp4 => new(new Mp4ReadOptions { TimestampMode = timestampMode, WarningHandler = warningHandler });
        private MatroskaReaderFactory Matroska => new(new() { WarningHandler = warningHandler });
        private AviReaderFactory Avi => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });
        private Av1AnnexBReaderFactory Av1 => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });
        private OggReaderFactory Ogg => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });

        private H264DecoderFactory Avc => new(null, warningHandler);
        private H264AnnexBDecoderFactory AnnexB => new(null, warningHandler);
        private HevcDecoderFactory Hevc => new(new() { ValidationMode = MediaValidationMode.Compatible, WarningHandler = warningHandler });
        private ProResDecoderFactory ProRes => new(null, warningHandler);
        private MjpegDecoderFactory Mjpeg => new(warningHandler: warningHandler);
        private Mpeg4DecoderFactory Mpeg4 => new(warningHandler);
        private AacDecoderFactory Aac => new(MediaValidationMode.Compatible, warningHandler);
        private HevcStreamMetadataReader HevcMetadata => new(MediaValidationMode.Compatible, warningHandler);
        private H264StreamMetadataReader AvcMetadata => new(new() { WarningHandler = warningHandler });

        private static MicrosoftMpeg4DecoderFactory[] MicrosoftVideo =>
            [new(MicrosoftMpeg4Configuration.Version3CodecId), new(MicrosoftMpeg4Configuration.Wmv2CodecId)];
        private static MicrosoftMpeg4StreamMetadataReader[] MicrosoftMetadata =>
            [new(MicrosoftMpeg4Configuration.Version3CodecId), new(MicrosoftMpeg4Configuration.Wmv2CodecId)];
        private static WaveCompressedAudioCodec[] Wave =>
        [
            new(WaveCompressedAudioEncoding.ALaw), new(WaveCompressedAudioEncoding.MuLaw),
            new(WaveCompressedAudioEncoding.ImaAdpcm), new(WaveCompressedAudioEncoding.MicrosoftAdpcm)
        ];
    }
}
