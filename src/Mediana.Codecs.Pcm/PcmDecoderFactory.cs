// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Core.Audio;
using Mediana.Core.Memory;

using Mediana.Formats.Audio;

namespace Mediana.Codecs.Pcm
{
    /// <summary>Decodes interleaved PCM described by container parameters or a WAVE format header.</summary>
    public class PcmDecoderFactory : IAudioDecoderFactory, IRandomAccessDecoderFactory
    {
        private readonly int maxSamplesPerFrame;

        public PcmDecoderFactory(int maxSamplesPerFrame = int.MaxValue)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxSamplesPerFrame);
            this.maxSamplesPerFrame = maxSamplesPerFrame;
        }

        public virtual string ImplementationId => "mediana.pcm";
        public virtual string CodecId => PcmConfiguration.CodecId;
        protected virtual EncodedStreamFormat ExpectedFormat => StreamFormats.WavePcm;

        public string? GetUnsupportedReason(EncodedStreamInfo stream)
        {
            Resolve(stream, out string? reason);
            return reason;
        }

        public IMediaCodec<MediaPacket, AudioFrame> Create(EncodedStreamInfo stream, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            PcmConfiguration configuration = Resolve(stream, out string? reason) ?? throw new NotSupportedException(reason);
            return new PcmDecoder(stream.StreamIndex, configuration, allocator, maxSamplesPerFrame);
        }

        public IRandomAccessInspector CreateRandomAccessInspector(EncodedStreamInfo stream)
        {
            PcmConfiguration configuration = Resolve(stream, out string? reason) ?? throw new NotSupportedException(reason);
            return new PcmRandomAccessInspector(stream.StreamIndex, configuration.BlockAlignment);
        }

        private PcmConfiguration? Resolve(EncodedStreamInfo stream, out string? reason)
        {
            ArgumentNullException.ThrowIfNull(stream);
            if (stream.Kind != MediaKind.Audio || stream.CodecId != CodecId)
            {
                reason = "The stream is not PCM audio.";
                return null;
            }
            if (CodecId == PcmConfiguration.CodecId && stream.Format is PcmSampleBlockFormat storage)
            {
                reason = null;
                return PcmConfiguration.FromSampleBlocks(storage);
            }
            reason = ExpectedFormat.GetUnsupportedReason(stream.Format);
            return reason is null ? ReadConfiguration(stream.Configuration.Span, out reason) : null;
        }

        protected virtual PcmConfiguration? ReadConfiguration(ReadOnlySpan<byte> bytes, out string? unsupportedReason) =>
            PcmConfiguration.ReadWaveFormat(bytes, out unsupportedReason);
    }
}
