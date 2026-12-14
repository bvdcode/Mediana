// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G722
{
    /// <summary>Encodes contiguous mono PCM16 or Float32 to G.722 payloads.</summary>
    public class G722EncoderFactory(G722Configuration? configuration = null) : IAudioEncoderFactory
    {
        public string ImplementationId => "mediana.g722.encoder";
        public string CodecId => G722Configuration.CodecId;

        public IMediaEncoder<AudioFrame> Create(AudioFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            G722Configuration settings = configuration ?? G722Configuration.Wideband64;
            if (!G722Encoder.IsSupported(format, settings.SampleRate))
            {
                throw new NotSupportedException("G.722 encoding requires mono PCM16 or Float32 at the configured sample rate.");
            }
            TimeBase clock = TimeBase.Common(timeBase, new TimeBase(1, settings.SampleRate));
            return new G722Encoder(settings, settings.CreateStreamInfo(clock, streamIndex), allocator);
        }
    }
}
