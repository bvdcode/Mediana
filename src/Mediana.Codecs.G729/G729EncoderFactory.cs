// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Codecs.G729
{
    /// <summary>Encodes sample-contiguous 8 kHz mono PCM16 or Float32 to G.729 speech packets.</summary>
    public class G729EncoderFactory : IAudioEncoderFactory
    {
        public string ImplementationId => "mediana.g729.encoder";
        public string CodecId => G729Speech.CodecId;

        public IMediaEncoder<AudioFrame> Create(AudioFormat format, TimeBase timeBase, MediaBufferAllocator allocator, int streamIndex = 0)
        {
            ArgumentNullException.ThrowIfNull(format);
            ArgumentNullException.ThrowIfNull(allocator);
            if (!IsSupported(format))
            {
                throw new NotSupportedException("G.729 encoding requires mono PCM16 or Float32 at 8000 Hz.");
            }
            TimeBase clock = TimeBase.Common(timeBase, G729Speech.SampleClock);
            EncodedStreamInfo stream = new(streamIndex, MediaKind.Audio, CodecId, StreamFormats.G729Speech, clock);
            return new G729AudioEncoder(stream, allocator);
        }

        internal static bool IsSupported(AudioFormat format) =>
            format.SampleRate == G729Speech.SampleRate && format.Channels.Count == 1 &&
            format.SampleFormat is AudioSampleFormat.Signed16 or AudioSampleFormat.Float32;
    }
}
