// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Alac
{
    /// <summary>Encodes mono or stereo interleaved signed PCM to independent ALAC packets.</summary>
    public class AlacEncoderFactory : IAudioEncoderFactory
    {
        private const int FrameLength = 4096;

        public string ImplementationId => "mediana.alac.encoder";
        public string CodecId => AlacConfiguration.CodecId;

        public IMediaEncoder<AudioFrame> Create(AudioFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            timeBase.Validate();
            if (format.Layout != AudioStorageLayout.Interleaved ||
                !(format.Channels.SequenceEqual(["front-center"]) || format.Channels.SequenceEqual(["mono"]) ||
                    format.Channels.SequenceEqual(["front-left", "front-right"])))
            {
                throw new NotSupportedException("ALAC encoding requires interleaved mono or left/right stereo PCM.");
            }
            int depth = format.SampleFormat switch
            {
                AudioSampleFormat.Signed16 => 16,
                AudioSampleFormat.Signed32 => 32,
                _ => throw new NotSupportedException("ALAC encoding requires signed16 or signed32 PCM.")
            };
            if (timeBase.Numerator != 1 || timeBase.Denominator % format.SampleRate != 0)
            {
                throw new NotSupportedException("The ALAC encoder clock must represent every sample exactly.");
            }
            int channels = format.Channels.Count;
            AlacConfiguration configuration = new(FrameLength, depth, 40, 10, 14, channels, 0, format.SampleRate);
            configuration = configuration with { MaximumFrameBytes = (uint)AlacPacketEncoder.MaximumBytes(configuration, FrameLength) };
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Audio, CodecId, StreamFormats.Alac, timeBase,
                configuration.ToDecoderConfiguration());
            return new AlacEncoder(format, configuration, stream, allocator);
        }
    }
}
