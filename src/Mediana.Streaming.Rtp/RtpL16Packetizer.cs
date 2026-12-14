// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Runtime.InteropServices;
using Mediana.Core.Audio;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Writes RFC 3551 L16 payloads from borrowed signed PCM16 in the negotiated channel order.</summary>
    public ref struct RtpL16Packetizer
    {
        private readonly int channels;
        private ReadOnlySpan<short> remaining;

        public RtpL16Packetizer(ReadOnlySpan<short> interleaved, int channelCount)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channelCount);
            if (interleaved.Length % channelCount != 0)
            {
                throw new ArgumentException("The input ends in an incomplete channel group.", nameof(interleaved));
            }
            channels = channelCount;
            remaining = interleaved;
        }

        /// <summary>Keep the frame alive and unchanged until the last payload has been written.</summary>
        public RtpL16Packetizer(AudioFrame frame)
        {
            ArgumentNullException.ThrowIfNull(frame);
            if (frame.Format.Layout != AudioStorageLayout.Interleaved || frame.Format.SampleFormat != AudioSampleFormat.Signed16)
            {
                throw new ArgumentException("L16 requires interleaved signed PCM16.", nameof(frame));
            }
            channels = frame.Format.Channels.Count;
            remaining = MemoryMarshal.Cast<byte, short>(frame.GetPlane(0).Span);
        }

        /// <summary>Writes complete channel groups, excluding the RTP header. Advance the timestamp by samplesPerChannel.</summary>
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out int samplesPerChannel)
        {
            if (remaining.IsEmpty)
            {
                written = 0;
                samplesPerChannel = 0;
                return false;
            }
            samplesPerChannel = Math.Min(remaining.Length, destination.Length / sizeof(short)) / channels;
            if (samplesPerChannel == 0)
            {
                throw new ArgumentException("The destination must fit all channels of one sample.", nameof(destination));
            }
            int count = samplesPerChannel * channels;
            Pcm16.WriteBigEndian(remaining[..count], destination);
            remaining = remaining[count..];
            written = count * sizeof(short);
            return true;
        }
    }
}
