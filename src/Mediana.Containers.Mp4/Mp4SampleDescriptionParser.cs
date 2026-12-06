// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Audio;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.Formats.Audio;

namespace Mediana.Containers.Mp4
{
    internal class Mp4SampleDescriptionParser(Mp4ParseBudget budget, bool quickTime, Mp4ReadOptions options)
    {
        private static EncodedStreamFormat OpaqueFormat { get; } = new("mp4.unconfigured", "mp4.sample", EncodedPacketBoundary.SampleBlock);

        public Mp4SampleDescription Parse(Mp4Box box, MediaKind kind, int streamIndex, bool configure, bool inspectingContainer)
        {
            Mp4Binary.FullBox(box.Payload.Span);
            uint count = Mp4Binary.UInt32(box.Payload.Span, 4);
            if (count != 1)
            {
                throw new NotSupportedException("MP4 requires one sample description per track.");
            }
            Mp4BoxCollection entries = new(box.Payload[8..], budget);
            if (entries.Boxes.Count != 1)
            {
                throw new InvalidDataException("The MP4 sample description count is inconsistent.");
            }
            Mp4Box entry = entries.Boxes[0];
            if (Mp4Binary.UInt16(entry.Payload.Span, 6) != 1)
            {
                throw new NotSupportedException("MP4 requires the first self-contained data reference.");
            }
            if (!configure)
            {
                return new(entry.Type, $"mp4.{Mp4Binary.FormatFourCc(entry.Type)}", OpaqueFormat, ReadOnlyMemory<byte>.Empty);
            }
            return (kind, entry.Type) switch
            {
                (MediaKind.Video, "avc1" or "avc3" or "hvc1" or "hev1" or "av01" or "mp4v" or "apco" or "apcs" or "apcn" or "apch" or "ap4h" or "ap4x") => ParseVideo(entry, streamIndex),
                (MediaKind.Audio, "alac") => ParseAlac(entry, budget),
                (MediaKind.Audio, "mp4a") => ParseAudio(entry, streamIndex, inspectingContainer),
                (MediaKind.Audio, "sowt") => ParseSowt(entry, budget),
                (MediaKind.Audio, "ac-3" or "ec-3") => ParseAc3(entry, budget),
                (MediaKind.Data, "tmcd") => ParseTimecode(entry),
                (MediaKind.Data, "mebx") => new(entry.Type, "mebx", StreamFormats.QuickTimeBoxedMetadata, entry.Payload[8..]),
                _ => throw new NotSupportedException($"MP4 sample entry '{Mp4Binary.FormatFourCc(entry.Type)}' is not supported.")
            };
        }

        private static Mp4SampleDescription ParseTimecode(Mp4Box entry)
        {
            Mp4Binary.Range(entry.Payload.Span, 0, 26);
            return new Mp4SampleDescription(entry.Type, "tmcd", StreamFormats.QuickTimeTimecode32, entry.Payload[8..]);
        }

        private Mp4SampleDescription ParseVideo(Mp4Box entry, int streamIndex)
        {
            Mp4Binary.Range(entry.Payload.Span, 0, 78);
            int width = Mp4Binary.UInt16(entry.Payload.Span, 24);
            int height = Mp4Binary.UInt16(entry.Payload.Span, 26);
            if (width == 0 || height == 0)
            {
                throw new InvalidDataException("The MP4 visual sample dimensions are invalid.");
            }
            Mp4BoxCollection children = new(entry.Payload[78..], budget, allowTerminator: true);
            RejectEncryption(children);
            (string codecId, EncodedStreamFormat format, ReadOnlyMemory<byte> configuration) = ReadVideoConfiguration(entry.Type, children, streamIndex);
            return new Mp4SampleDescription(entry.Type, codecId, format, configuration, Width: width, Height: height,
                ColorDescriptions: Mp4ColorDescriptionParser.Read(children), AspectRatioDescription: Mp4AspectRatioParser.Read(children, quickTime));
        }

        private (string CodecId, EncodedStreamFormat Format, ReadOnlyMemory<byte> Configuration) ReadVideoConfiguration(
            string sampleType, Mp4BoxCollection children, int streamIndex)
        {
            switch (sampleType)
            {
                case "apco":
                case "apcs":
                case "apcn":
                case "apch":
                case "ap4h":
                case "ap4x":
                    return (ProResFrameHeader.CodecId, StreamFormats.ProRes, ReadOnlyMemory<byte>.Empty);
                case "mp4v":
                    Mp4ElementaryStreamDescriptor descriptor = new(options.ValidationMode);
                    ReadOnlyMemory<byte> visual = descriptor.ReadVisualConfiguration(children.Required("esds").Payload);
                    ReportDescriptorRecovery(descriptor, streamIndex);
                    return (Mpeg4VisualConfiguration.CodecId, StreamFormats.Mpeg4Visual, visual);
                case "avc1":
                case "avc3":
                    ReadOnlyMemory<byte> avc = children.Required("avcC").Payload;
                    if (avc.Length < 7 || avc.Span[0] != 1)
                    {
                        throw new InvalidDataException("The MP4 AVC configuration record is invalid.");
                    }
                    return ("h264", StreamFormats.Avc, avc);
                case "hvc1":
                case "hev1":
                    ReadOnlyMemory<byte> hevc = children.Required("hvcC").Payload;
                    HevcDecoderConfiguration.Read(hevc);
                    return (HevcDecoderConfiguration.CodecId, StreamFormats.Hevc, hevc);
                case "av01":
                    ReadOnlyMemory<byte> av1 = children.Required("av1C").Payload;
                    Av1CodecConfigurationRecord.Read(av1.Span);
                    return (Av1CodecConfigurationRecord.CodecId, StreamFormats.Av1, av1);
                default:
                    throw new InvalidOperationException("The MP4 video sample entry mapping is inconsistent.");
            }
        }

        private Mp4SampleDescription ParseAudio(Mp4Box entry, int streamIndex, bool inspectingContainer)
        {
            (ushort version, int headerLength, int channels, int rate) = Mp4SoundDescriptionHeader.Read(entry.Payload.Span);
            Mp4BoxCollection children = new(entry.Payload[headerLength..], budget);
            RejectEncryption(children);
            ReadOnlyMemory<byte> descriptor = ReadAudioDescriptor(children, version, budget);
            Mp4ElementaryStreamDescriptor reader = new(options.ValidationMode);
            string codecId;
            ReadOnlyMemory<byte> configuration;
            try
            {
                (codecId, configuration) = reader.ReadAudioConfiguration(descriptor);
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException &&
                inspectingContainer && options.ValidationMode.AllowsRecovery())
            {
                options.WarningHandler?.Invoke($"MP4 audio stream {streamIndex} has an unreadable esds. Encoded samples remain available. {error.Message}");
                return new(entry.Type, "mp4.mp4a", OpaqueFormat, ReadOnlyMemory<byte>.Empty,
                    AudioChannels: channels, AudioSampleRate: rate);
            }
            ReportDescriptorRecovery(reader, streamIndex);
            EncodedStreamFormat format = codecId switch
            {
                "aac" => StreamFormats.Aac,
                "mp3" => StreamFormats.Mp3,
                _ => throw new NotSupportedException("Unsupported MP4 audio representation.")
            };
            return new Mp4SampleDescription(entry.Type, codecId, format, configuration,
                AudioChannels: channels, AudioSampleRate: rate);
        }

        private void ReportDescriptorRecovery(Mp4ElementaryStreamDescriptor reader, int streamIndex)
        {
            if (reader.RecoveredLength)
            {
                options.WarningHandler?.Invoke($"MP4 stream {streamIndex} has an oversized esds wrapper. Its complete decoder configuration was read within the enclosing descriptor.");
            }
        }

        private static Mp4SampleDescription ParseAlac(Mp4Box entry, Mp4ParseBudget budget)
        {
            (_, int headerLength, _, _) = Mp4SoundDescriptionHeader.Read(entry.Payload.Span);
            Mp4BoxCollection children = new(entry.Payload[headerLength..], budget);
            RejectEncryption(children);
            ReadOnlyMemory<byte> payload = children.Required("alac").Payload;
            Mp4Binary.FullBox(payload.Span);
            ReadOnlyMemory<byte> configuration = payload[4..];
            AlacConfiguration parsed = AlacConfiguration.Read(configuration.Span);
            return new(entry.Type, AlacConfiguration.CodecId, StreamFormats.Alac, configuration,
                AudioChannels: parsed.ChannelCount, AudioSampleRate: parsed.SampleRate);
        }

        private static Mp4SampleDescription ParseSowt(Mp4Box entry, Mp4ParseBudget budget)
        {
            (ushort version, int headerLength, int channels, int rate) = Mp4SoundDescriptionHeader.Read(entry.Payload.Span, linearPcm: true);
            ReadOnlySpan<byte> data = entry.Payload.Span;
            if (Mp4Binary.UInt16(data, 18) != 16 || rate == 0 || channels > 32)
            {
                throw new NotSupportedException("QuickTime sowt requires 16-bit PCM with a supported channel count and a positive sample rate.");
            }
            if (version == 1 && (Mp4Binary.UInt32(data, 28) != 1 || Mp4Binary.UInt32(data, 32) != sizeof(short) ||
                Mp4Binary.UInt32(data, 36) != channels * sizeof(short) || Mp4Binary.UInt32(data, 40) != sizeof(short)))
            {
                throw new InvalidDataException("QuickTime sowt version 1 declares inconsistent PCM sample sizes.");
            }
            Mp4BoxCollection children = new(entry.Payload[headerLength..], budget, allowTerminator: true);
            RejectEncryption(children);
            string[] layout = channels switch
            {
                1 => ["mono"],
                2 => ["front-left", "front-right"],
                _ => Enumerable.Range(0, channels).Select(index => $"discrete-{index}").ToArray()
            };
            AudioFormat format = new(rate, AudioSampleFormat.Signed16, AudioStorageLayout.Interleaved, layout);
            return new(entry.Type, PcmConfiguration.CodecId, StreamFormats.WavePcm, PcmConfiguration.WriteWaveFormat(format),
                AudioChannels: channels, AudioSampleRate: rate);
        }

        private static Mp4SampleDescription ParseAc3(Mp4Box entry, Mp4ParseBudget budget)
        {
            Mp4Binary.Range(entry.Payload.Span, 0, 28);
            if (Mp4Binary.UInt32(entry.Payload.Span, 8) != 0 || Mp4Binary.UInt32(entry.Payload.Span, 12) != 0)
            { throw new InvalidDataException("The MP4 AC-3 sample entry reserved fields must be zero."); }
            Mp4BoxCollection children = new(entry.Payload[28..], budget);
            RejectEncryption(children);
            switch (entry.Type)
            {
                case "ac-3":
                    ReadOnlyMemory<byte> ac3 = children.Required("dac3").Payload;
                    Ac3SpecificConfiguration standard = Ac3SpecificConfiguration.Read(ac3.Span);
                    return new(entry.Type, Ac3FrameHeader.CodecId, StreamFormats.Ac3Mp4, ac3,
                        AudioChannels: standard.ChannelCount, AudioSampleRate: standard.SampleRate);
                case "ec-3":
                    ReadOnlyMemory<byte> eac3 = children.Required("dec3").Payload;
                    Eac3SubstreamConfiguration enhanced = Eac3SpecificConfiguration.Read(eac3.Span).Substreams[0];
                    return new(entry.Type, Ac3FrameHeader.EnhancedCodecId, StreamFormats.Eac3Mp4, eac3,
                        AudioChannels: enhanced.ChannelCount, AudioSampleRate: enhanced.SampleRate);
                default:
                    throw new InvalidOperationException("The MP4 AC-3 sample entry mapping is inconsistent.");
            }
        }

        private static ReadOnlyMemory<byte> ReadAudioDescriptor(Mp4BoxCollection children, ushort version, Mp4ParseBudget budget)
        {
            switch (version)
            {
                case 0:
                    return children.Required("esds").Payload;
                case 1:
                case 2:
                    if (children.Optional("esds") is not null)
                    {
                        throw new InvalidDataException("QuickTime version 1/2 MPEG-4 audio requires its descriptor inside wave.");
                    }
                    Mp4BoxCollection wave = new(children.Required("wave").Payload, budget);
                    RejectEncryption(wave);
                    ReadOnlyMemory<byte> format = wave.Required("frma").Payload;
                    if (format.Length != 4 || !format.Span.SequenceEqual("mp4a"u8))
                    {
                        throw new InvalidDataException("The QuickTime wave format does not match its mp4a sample entry.");
                    }
                    return wave.Required("esds").Payload;
                default:
                    throw new NotSupportedException($"QuickTime sound sample description version {version} is not supported.");
            }
        }

        private static void RejectEncryption(Mp4BoxCollection children)
        {
            if (children.Optional("sinf") is not null)
            {
                throw new NotSupportedException("Encrypted MP4 sample entries are not supported.");
            }
        }
    }
}
