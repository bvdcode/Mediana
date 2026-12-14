// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Mp4
{
    internal partial class Mp4SampleDescriptionParser
    {
        public Mp4SampleDescription ResolveSampleWidth(Mp4SampleDescription description, Mp4BoxCollection boxes, int streamIndex)
        {
            if (description.SampleEntry != "ipcm" || description.Format is not PcmSampleBlockFormat { BitsPerSample: 32 } pcm)
            {
                return description;
            }
            ReadOnlySpan<byte> sizes = boxes.Required("stsz").Payload.Span;
            int packedBytes = pcm.ChannelCount * 3;
            if (Mp4Binary.UInt32(sizes, 4) != packedBytes || Mp4Binary.UInt32(sizes, 8) == 0)
            {
                return description;
            }
            Mp4Table times = new(boxes.Required("stts").Payload, 8);
            if (!options.ValidationMode.AllowsRecovery() || times.Count != 1 || times.UInt32(0, 4) != 1 ||
                times.UInt32(0) != Mp4Binary.UInt32(sizes, 8))
            {
                throw new InvalidDataException("The ipcm sample size disagrees with the declared 32-bit PCM precision.");
            }
            options.WarningHandler?.Invoke($"MP4 stream {streamIndex} declares 32-bit ipcm but contains three bytes per channel and sample. Reading packed 24-bit PCM.");
            PcmSampleBlockFormat storage = new(pcm.SampleRate, pcm.ChannelCount, 24, false, pcm.IsBigEndian);
            return description with { Format = storage, PcmFrameBytes = storage.BlockAlignment };
        }

        private static Mp4SampleDescription ParseSampleBlocks(Mp4Box entry, Mp4ParseBudget budget)
        {
            ReadOnlySpan<byte> data = entry.Payload.Span;
            (ushort version, int headerLength, int channels, int rate) = Mp4SoundDescriptionHeader.Read(data, sampleBlocks: true);
            if (rate <= 0 || channels > 32)
            {
                throw new NotSupportedException("Sample blocks require a positive sample rate and up to 32 channels.");
            }
            Mp4BoxCollection children = new(entry.Payload[headerLength..], budget, allowTerminator: true);
            RejectEncryption(children);
            if (version == 2 && entry.Type != "lpcm")
            {
                throw new NotSupportedException("QuickTime version 2 sample blocks require the lpcm sample entry.");
            }
            int precision = Mp4Binary.UInt16(data, 18);
            if (entry.Type is "alaw" or "ulaw")
            {
                if (precision is not (8 or 16))
                {
                    throw new InvalidDataException("QuickTime G.711 requires 8- or 16-bit sample precision.");
                }
                if (version == 1)
                {
                    ValidatePacketSize(data, 1, channels);
                }
                WaveCompressedAudioEncoding encoding = entry.Type switch
                {
                    "alaw" => WaveCompressedAudioEncoding.ALaw,
                    "ulaw" => WaveCompressedAudioEncoding.MuLaw,
                    _ => throw new InvalidOperationException()
                };
                G711Configuration law = new(encoding, rate, channels);
                return new(entry.Type, law.CodecId, law.Format, law.WriteWaveFormat(),
                    AudioChannels: channels, AudioSampleRate: rate, PcmFrameBytes: channels);
            }

            PcmSampleBlockFormat storage = entry.Type switch
            {
                "lpcm" when version == 2 => ReadLinearPcm(data, rate, channels),
                "ipcm" or "fpcm" when version == 0 => ReadIsoPcm(children, entry.Type, rate, channels),
                "sowt" or "twos" when precision == 16 => new(rate, channels, 16, false, entry.Type == "twos"),
                "raw " when precision == 8 => new(rate, channels, 8, false, false),
                "in24" or "in32" or "fl32" or "fl64" => ReadQuickTimePcm(children, budget, entry.Type, rate, channels),
                _ => throw new NotSupportedException("The PCM sample entry version or precision is not supported.")
            };
            if (version == 1)
            {
                ValidatePacketSize(data, storage.BitsPerSample / 8, channels);
            }
            if (entry.Type == "sowt")
            {
                byte[] format = PcmConfiguration.WriteWaveFormat(PcmConfiguration.FromSampleBlocks(storage).Format);
                return new(entry.Type, PcmConfiguration.CodecId, StreamFormats.WavePcm, format,
                    AudioChannels: channels, AudioSampleRate: rate, PcmFrameBytes: storage.BlockAlignment);
            }
            return new(entry.Type, PcmConfiguration.CodecId, storage, ReadOnlyMemory<byte>.Empty,
                AudioChannels: channels, AudioSampleRate: rate, PcmFrameBytes: storage.BlockAlignment);
        }

        private static void ValidatePacketSize(ReadOnlySpan<byte> data, int sampleBytes, int channels)
        {
            if (Mp4Binary.UInt32(data, 28) != 1 || Mp4Binary.UInt32(data, 32) != sampleBytes ||
                Mp4Binary.UInt32(data, 36) != channels * sampleBytes || Mp4Binary.UInt32(data, 40) != sizeof(short))
            {
                throw new InvalidDataException("QuickTime version 1 declares inconsistent sample sizes.");
            }
        }

        private static PcmSampleBlockFormat ReadIsoPcm(Mp4BoxCollection children, string type, int rate, int channels)
        {
            ReadOnlySpan<byte> config = children.Required("pcmC").Payload.Span;
            Mp4Binary.FullBox(config);
            if (config.Length != 6 || config[4] > 1 || (type == "ipcm" && config[5] is not (16 or 24 or 32)))
            {
                throw new NotSupportedException("The ISO PCM configuration is not supported.");
            }
            return new(rate, channels, config[5], type == "fpcm", bigEndian: config[4] == 0);
        }

        private static PcmSampleBlockFormat ReadQuickTimePcm(Mp4BoxCollection children, Mp4ParseBudget budget,
            string type, int rate, int channels)
        {
            Mp4Box? order = children.Optional("enda");
            if (children.Optional("wave") is Mp4Box wrapper)
            {
                Mp4BoxCollection wave = new(wrapper.Payload, budget, allowTerminator: true);
                RejectEncryption(wave);
                if (wave.Optional("frma") is Mp4Box format &&
                    (format.Payload.Length != 4 || Mp4Binary.FourCc(format.Payload.Span, 0) != type))
                {
                    throw new InvalidDataException("QuickTime wave and PCM format declarations disagree.");
                }
                if (wave.Optional("enda") is Mp4Box nested)
                {
                    if (order is not null)
                    {
                        throw new InvalidDataException("The QuickTime byte order is declared twice.");
                    }
                    order = nested;
                }
            }
            bool bigEndian = true;
            if (order is Mp4Box endian)
            {
                if (endian.Payload.Length != 2 || Mp4Binary.UInt16(endian.Payload.Span, 0) > 1)
                {
                    throw new InvalidDataException("The QuickTime PCM byte order is invalid.");
                }
                bigEndian = Mp4Binary.UInt16(endian.Payload.Span, 0) == 0;
            }
            int bits = type switch
            {
                "in24" => 24,
                "in32" or "fl32" => 32,
                "fl64" => 64,
                _ => throw new InvalidOperationException()
            };
            return new(rate, channels, bits, type is "fl32" or "fl64", bigEndian);
        }

        private static PcmSampleBlockFormat ReadLinearPcm(ReadOnlySpan<byte> data, int rate, int channels)
        {
            const uint floating = 1, bigEndian = 2, signed = 4, packed = 8;
            uint bits = Mp4Binary.UInt32(data, 48);
            uint flags = Mp4Binary.UInt32(data, 52);
            const uint signedInteger = packed | signed;
            const uint ieeeFloat = packed | floating;
            bool isFloat = (flags & ~bigEndian) switch
            {
                packed when bits == 8 => false,
                signedInteger when bits is 16 or 24 or 32 => false,
                ieeeFloat when bits is 32 or 64 => true,
                _ => throw new NotSupportedException("QuickTime lpcm requires packed interleaved PCM samples.")
            };
            if (Mp4Binary.UInt32(data, 56) != channels * (bits / 8) || Mp4Binary.UInt32(data, 60) != 1)
            {
                throw new InvalidDataException("QuickTime lpcm declares inconsistent sample sizes.");
            }
            return new(rate, channels, (int)bits, isFloat, (flags & bigEndian) != 0);
        }
    }
}
