// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Codecs.Aac;
using Mediana.Codecs.Mp3;
using Mediana.Containers;
using Mediana.Containers.Mp3;
using Mediana.Containers.Mp4;
using Mediana.Containers.MpegTs;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana
{
    internal class MediaOutputProfile(MediaConversionOptions options)
    {
        internal MediaConversionOptions Options { get; } = options;
        internal IContainerWriterFactory Writer { get; } = options.Format switch
        {
            MediaOutputFormat.Mp4 or MediaOutputFormat.M4a => new Mp4WriterFactory(),
            MediaOutputFormat.MpegTs => new MpegTsWriterFactory(),
            MediaOutputFormat.Mp3 => new Mp3WriterFactory(),
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };
        internal IAudioEncoderFactory AudioEncoder { get; } = options.Format switch
        {
            MediaOutputFormat.Mp3 => new Mp3EncoderFactory(options.AudioBitRate is int rate ? new() { BitRate = rate } : null),
            MediaOutputFormat.Mp4 or MediaOutputFormat.M4a or MediaOutputFormat.MpegTs => new AacEncoderFactory(options.AudioEncoder()),
            _ => throw new ArgumentOutOfRangeException(nameof(options))
        };

        internal bool CanCopySequential(EncodedStreamInfo stream, MediaBufferAllocator allocator) => Writer switch
        {
            MpegTsWriterFactory => (stream.DisplayMatrix is null || stream.DisplayMatrix == VideoDisplayMatrix.Identity) &&
                MpegTsWriter.GetUnsupportedReason(stream, allocator) is null,
            Mp3WriterFactory => stream.CodecId == Mp3FrameHeader.CodecId &&
                StreamFormats.Mp3.GetUnsupportedReason(stream.Format) is null && stream.Configuration.Length >= 4,
            Mp4WriterFactory => false,
            _ => throw new InvalidOperationException("Unknown output writer.")
        };
    }
}
