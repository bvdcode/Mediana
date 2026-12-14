// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private static EncodedStreamInfo CreateAudioStream(int streamIndex, uint sampleSize, TimeBase clock, MediaDuration duration,
            ReadOnlySpan<byte> format)
        {
            if (format.Length < 16)
            {
                throw new InvalidDataException("An AVI audio stream requires a complete WAVE format.");
            }
            ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(format);
            if (tag == 0x55)
            {
                return new(streamIndex, MediaKind.Audio, Mp3FrameHeader.CodecId, StreamFormats.Mp3, clock, format, codedDuration: duration);
            }
            PcmConfiguration? pcm = PcmConfiguration.ReadWaveFormat(format, out _);
            if (pcm is not null)
            {
                if (clock != new TimeBase(1, pcm.Format.SampleRate) || sampleSize != pcm.BlockAlignment)
                {
                    throw new NotSupportedException("AVI PCM requires its declared sample clock and block alignment to agree.");
                }
                return new(streamIndex, MediaKind.Audio, PcmConfiguration.CodecId, StreamFormats.WavePcm, clock, format, codedDuration: duration);
            }
            if ((WaveCompressedAudioEncoding)tag is WaveCompressedAudioEncoding.ALaw or WaveCompressedAudioEncoding.MuLaw
                or WaveCompressedAudioEncoding.ImaAdpcm or WaveCompressedAudioEncoding.MicrosoftAdpcm)
            {
                WaveCompressedAudioConfiguration compressed = WaveCompressedAudioConfiguration.ReadWaveFormat(format)!;
                TimeBase blockClock = new(compressed.SamplesPerBlock, compressed.DecodedFormat.SampleRate);
                if (sampleSize == compressed.BlockAlignment && clock == blockClock)
                {
                    return new(streamIndex, MediaKind.Audio, compressed.CodecId,
                        WaveCompressedAudioConfiguration.GetStreamFormat(compressed.Encoding), clock, format, codedDuration: duration);
                }
            }
            return new(streamIndex, MediaKind.Audio, $"avi.wave-{tag:x4}", NativeFormat, clock, format, codedDuration: duration);
        }
    }
}
