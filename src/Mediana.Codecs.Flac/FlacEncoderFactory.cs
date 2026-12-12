// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.Flac
{
    /// <summary>Encodes interleaved signed PCM in the default FLAC speaker order. An explicit precision requires
    /// the source values to be left-aligned with zero padding in their PCM storage.</summary>
    public class FlacEncoderFactory(int? bitsPerSample = null) : IAudioEncoderFactory
    {
        private const int BlockSamples = 4096;

        public string ImplementationId => "mediana.flac.encoder";
        public string CodecId => FlacConfiguration.CodecId;
        /// <summary>Evaluates a linear predictor as an additional candidate for smaller encoded frames.</summary>
        public bool EnableLinearPrediction { get; init; }

        public IMediaEncoder<AudioFrame> Create(AudioFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentOutOfRangeException.ThrowIfNegative(streamIndex);
            timeBase.Validate();
            if (format.Layout != AudioStorageLayout.Interleaved || format.Channels.Count > 8)
            {
                throw new NotSupportedException("FLAC encoding requires interleaved PCM with at most eight channels.");
            }
            int storageBits = format.SampleFormat switch
            {
                AudioSampleFormat.Signed16 => 16,
                AudioSampleFormat.Signed32 => 32,
                _ => throw new NotSupportedException("FLAC encoding requires signed16 or signed32 PCM storage.")
            };
            int precision = bitsPerSample ?? storageBits;
            ArgumentOutOfRangeException.ThrowIfLessThan(precision, 4);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(precision, storageBits);
            if (timeBase.Numerator != 1 || timeBase.Denominator % format.SampleRate != 0)
            {
                throw new NotSupportedException("The FLAC encoder clock must represent every sample exactly.");
            }
            byte[] information = FlacConfiguration.CreateFixedBlockStreamInfo(BlockSamples, format.SampleRate, format.Channels.Count, precision);
            FlacConfiguration configuration = FlacConfiguration.ReadStreamInfo(information);
            if (!format.Channels.SequenceEqual(configuration.GetDefaultChannelOrder()) && !format.Channels.SequenceEqual(["mono"]))
            {
                throw new NotSupportedException("FLAC encoding requires the default FLAC channel order.");
            }
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Audio, CodecId, StreamFormats.FlacFrame, timeBase, information);
            return new FlacEncoder(format, configuration, stream, allocator, EnableLinearPrediction);
        }
    }
}
