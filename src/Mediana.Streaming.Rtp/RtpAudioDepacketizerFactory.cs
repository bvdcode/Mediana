// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Creates RTP depacketizers for supported L16, G.711, G.722, G.726, G.729 speech and Opus mappings.</summary>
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
            if (encoding == "L16")
            {
                RtpL16Format? format = RtpL16Format.FromMapping(payload);
                if (format is null)
                {
                    return null;
                }
                EncodedStreamInfo stream = new(streamIndex, MediaKind.Audio, PcmConfiguration.CodecId, format,
                    new TimeBase(1, format.SampleRate));
                return new RtpAudioDepacketizer(stream, format.GetSampleCount, allocator, independent: true,
                    copyPayload: static (input, output) => Pcm16.ReadBigEndian(input, MemoryMarshal.Cast<byte, short>(output)));
            }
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
            if (encoding is "PCMA" or "PCMU")
            {
                if ((payload.PayloadType is 0 or 8 && (payload.ClockRate != 8000 || payload.Channels != 1)) ||
                    payload.ClockRate <= 0 || payload.Channels is < 1 or > WaveCompressedAudioConfiguration.MaximumChannels ||
                    (long)payload.ClockRate * payload.Channels > uint.MaxValue)
                {
                    return null;
                }
                WaveCompressedAudioEncoding law = encoding switch
                {
                    "PCMA" => WaveCompressedAudioEncoding.ALaw,
                    "PCMU" => WaveCompressedAudioEncoding.MuLaw,
                    _ => throw new InvalidOperationException()
                };
                G711Configuration g711 = new(law, payload.ClockRate, payload.Channels);
                EncodedStreamInfo stream = g711.CreateStreamInfo(new TimeBase(1, payload.ClockRate), streamIndex);
                return new RtpAudioDepacketizer(stream, data => g711.GetSampleCount(data.Length), allocator, independent: true);
            }
            if (payload.ClockRate != 8000 || payload.Channels != 1)
            {
                return null;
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
    }
}
