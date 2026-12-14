// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Creates RTP depacketizers for supported G.711, G.722, G.726, G.729 speech and Opus mappings.</summary>
    public class RtpAudioDepacketizerFactory : IRtpDepacketizerFactory
    {
        public IRtpDepacketizer? Create(RtpPayloadDescription payload, int streamIndex, MediaBufferAllocator allocator)
        {
            ArgumentNullException.ThrowIfNull(payload);
            ArgumentNullException.ThrowIfNull(allocator);
            if (payload.Kind != MediaKind.Audio)
            {
                return null;
            }
            string encoding = payload.Encoding.ToUpperInvariant();
            if (encoding == "OPUS" && payload.ClockRate == 48000 && payload.Channels == 2)
            {
                byte[] identification = new byte[19];
                "OpusHead"u8.CopyTo(identification);
                identification[8] = 1;
                identification[9] = 2;
                BinaryPrimitives.WriteInt32LittleEndian(identification.AsSpan(12), payload.ClockRate);
                EncodedStreamInfo opus = new(streamIndex, MediaKind.Audio, "opus", StreamFormats.Opus,
                    new TimeBase(1, payload.ClockRate), identification);
                return new RtpAudioDepacketizer(opus, static data => OpusPacketInfo.ReadTiming(data).SampleCount, allocator);
            }
            if (payload.ClockRate != 8000 || payload.Channels != 1)
            {
                return null;
            }
            if (encoding is "PCMA" or "PCMU")
            {
                bool alaw = encoding == "PCMA";
                return new RtpAudioDepacketizer(CreateG711Stream(alaw, streamIndex), static data => data.Length, allocator, independent: true);
            }
            if (encoding == "G722")
            {
                return new RtpAudioDepacketizer(G722Configuration.Wideband64.CreateStreamInfo(G722Configuration.RtpTimeBase, streamIndex),
                    static data => data.Length, allocator);
            }
            if (encoding == "G729")
            {
                return new RtpAudioDepacketizer(G729Speech.CreateStreamInfo(streamIndex),
                    static data => G729Speech.GetFrameCount(data.Length) * G729Speech.SamplesPerFrame, allocator);
            }

            int rate = encoding switch
            {
                "G726-16" or "AAL2-G726-16" => 16000,
                "G726-24" or "AAL2-G726-24" => 24000,
                "G726-32" or "AAL2-G726-32" => 32000,
                "G726-40" or "AAL2-G726-40" => 40000,
                _ => 0
            };
            if (rate == 0)
            {
                return null;
            }
            G726Packing packing = encoding.StartsWith("AAL2-", StringComparison.Ordinal)
                ? G726Packing.MostSignificantFirst : G726Packing.LeastSignificantFirst;
            G726Configuration configuration = new(rate, packing);
            return new RtpAudioDepacketizer(configuration.CreateStreamInfo(G726Configuration.SampleClock, streamIndex),
                data => configuration.GetSampleCapacity(data.Length), allocator);
        }

        private static EncodedStreamInfo CreateG711Stream(bool alaw, int streamIndex)
        {
            Span<byte> format = stackalloc byte[16];
            WaveCompressedAudioEncoding encoding = alaw ? WaveCompressedAudioEncoding.ALaw : WaveCompressedAudioEncoding.MuLaw;
            BinaryPrimitives.WriteUInt16LittleEndian(format, (ushort)encoding);
            BinaryPrimitives.WriteUInt16LittleEndian(format[2..], 1);
            BinaryPrimitives.WriteInt32LittleEndian(format[4..], 8000);
            BinaryPrimitives.WriteInt32LittleEndian(format[8..], 8000);
            BinaryPrimitives.WriteUInt16LittleEndian(format[12..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(format[14..], 8);
            return new(streamIndex, MediaKind.Audio, WaveCompressedAudioConfiguration.GetCodecId(encoding),
                WaveCompressedAudioConfiguration.GetStreamFormat(encoding), new TimeBase(1, 8000), format);
        }
    }
}
