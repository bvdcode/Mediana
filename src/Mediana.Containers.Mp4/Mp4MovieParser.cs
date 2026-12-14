// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Mp4
{
    internal static class Mp4MovieParser
    {
        public static Mp4Movie Parse(ReadOnlyMemory<byte> metadata, IReadOnlyList<Mp4MovieFragment> fragments, IReadOnlyList<Mp4DataRange> dataRanges,
            Mp4ReadOptions options, Mp4ParseBudget budget, bool quickTime, DateTimeKind calendarKind,
            ContainerStreamSelection? selection, CancellationToken cancellationToken)
        {
            Mp4BoxCollection movie = new(metadata, budget);
            if (movie.Optional("cmov") is not null)
            {
                throw new NotSupportedException("Compressed QuickTime movie headers are not supported.");
            }
            Mp4Box movieHeader = movie.Required("mvhd");
            (TimeBase timeBase, MediaDuration? duration, Mp4HeaderDates movieDates) = ReadTimeHeader(movieHeader, 100, 112, calendarKind);
            VideoDisplayMatrix movieMatrix = Mp4DisplayMatrixParser.Read(movieHeader.Payload.Span,
                movieHeader.Payload.Span[0] == 0 ? 36 : 48);
            List<Mp4TrackInfo> tracks = [];
            List<IMp4SampleIndex> tables = [];
            Mp4Box? fragmentDefaults = movie.Optional("mvex");
            HashSet<uint> trackIds = [];
            Mp4SampleDescriptionParser descriptions = new(budget, quickTime, options);
            int? selectedIndex = selection?.StreamIndex;
            foreach (Mp4Box box in movie.Boxes.Where(box => box.Type == "trak"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (tracks.Count == options.MaxTracks)
                {
                    throw new NotSupportedException("The MP4 track count exceeds the configured limit.");
                }
                Mp4BoxCollection track = new(box.Payload, budget);
                ReadOnlyMemory<byte> trackHeader = track.Required("tkhd").Payload;
                byte version = Version(trackHeader.Span, allowFlags: true);
                Mp4Binary.Range(trackHeader.Span, 0, version == 0 ? 84 : 96);
                Mp4HeaderDates trackDates = Mp4HeaderDateParser.Read(trackHeader.Span, calendarKind);
                uint trackId = Mp4Binary.UInt32(trackHeader.Span, version == 0 ? 12 : 20);
                if (trackId == 0 || !trackIds.Add(trackId))
                {
                    throw new InvalidDataException("MP4 track identifiers must be nonzero and unique.");
                }
                MediaDuration? presentationDuration = ReadDuration(trackHeader.Span,
                    version == 0 ? 20 : 28, version, timeBase);
                VideoDisplayMatrix trackMatrix = Mp4DisplayMatrixParser.Read(trackHeader.Span, version == 0 ? 40 : 52);
                Mp4BoxCollection media = new(track.Required("mdia").Payload, budget);
                Mp4Box mediaHeader = media.Required("mdhd");
                (TimeBase trackTimeBase, MediaDuration? mediaDuration, Mp4HeaderDates mediaDates) = ReadTimeHeader(mediaHeader, 24, 36, calendarKind);
                Mp4LanguageInfo language = Mp4LanguageParser.Parse(mediaHeader.Payload.Span, media.Optional("elng"), quickTime, budget);
                ReadOnlyMemory<byte> handler = media.Required("hdlr").Payload;
                Mp4Binary.FullBox(handler.Span);
                Mp4Binary.Range(handler.Span, 0, 24);
                string handlerType = Mp4Binary.FourCc(handler.Span, 8);
                MediaKind kind = handlerType switch
                {
                    "vide" => MediaKind.Video,
                    "soun" => MediaKind.Audio,
                    "tmcd" or "meta" => MediaKind.Data,
                    _ when selection is { Kind: MediaKind.Video or MediaKind.Audio } => MediaKind.Data,
                    _ => throw new NotSupportedException($"MP4 track handler '{Mp4Binary.FormatFourCc(handlerType)}' is not supported.")
                };
                int streamIndex = tracks.Count;
                if (selection?.Kind == kind)
                {
                    selectedIndex ??= streamIndex;
                }
                bool configure = selection is null || (selection.Kind == kind && selectedIndex == streamIndex);
                Mp4BoxCollection mediaInfo = new(media.Required("minf").Payload, budget);
                ValidateDataReference(mediaInfo, budget);
                Mp4BoxCollection sampleBoxes = new(mediaInfo.Required("stbl").Payload, budget);
                Mp4SampleDescription description = descriptions.Parse(sampleBoxes.Required("stsd"), kind, streamIndex, configure, selection is null);
                if (description.Configuration.Length > options.MaxCodecConfigurationBytes)
                {
                    throw new NotSupportedException("The MP4 codec configuration exceeds the configured limit.");
                }
                int pcmFrameBytes = 0;
                if (description.PcmFrameBytes > 0 && trackTimeBase.Denominator == description.AudioSampleRate && fragmentDefaults is null)
                {
                    description = descriptions.ResolveSampleWidth(description, sampleBoxes, streamIndex);
                    pcmFrameBytes = description.PcmFrameBytes;
                }
                Mp4SampleTable sampleTable = new(sampleBoxes, options, dataRanges, quickTime, cancellationToken, pcmFrameBytes);
                IMp4SampleIndex table = sampleTable.PcmFrameBytes == 0
                    ? sampleTable : new Mp4LinearPcmIndex(sampleTable, options.MaxSamplesPerTrack, cancellationToken);
                ContainerPacketIndexInfo packetIndex = new(table.SampleCount, table.PayloadBytes,
                    new MediaDuration(table.DecodeDurationTicks, trackTimeBase));
                VideoDisplayMatrix? displayMatrix = kind switch
                {
                    MediaKind.Video => trackMatrix.Then(movieMatrix),
                    MediaKind.Audio => null,
                    MediaKind.Data => null,
                    _ => throw new InvalidDataException("Unsupported MP4 track kind.")
                };
                EncodedStreamInfo stream = new(streamIndex, kind, description.CodecId, description.Format,
                    trackTimeBase, description.Configuration.Span, displayMatrix, codedDuration: packetIndex.DecodeDuration,
                    colorDescription: Mp4ColorDescriptionParser.Select(description.ColorDescriptions),
                    aspectRatioDescription: description.AspectRatioDescription)
                {
                    CodecFourCc = description.SampleEntry is "avc1" or "avc3"
                        ? (uint)description.SampleEntry[0] | (uint)description.SampleEntry[1] << 8 |
                            (uint)description.SampleEntry[2] << 16 | (uint)description.SampleEntry[3] << 24
                        : null
                };
                IReadOnlyList<Mp4Edit> edits = ReadEdits(track, timeBase, options, budget);
                Mp4MetadataScope trackMetadata = new Mp4MetadataParser(metadata, options, budget).Parse(track, "trak", media);
                tracks.Add(new Mp4TrackInfo(trackId, stream, description.SampleEntry, mediaDuration,
                    presentationDuration, edits, description.Width, description.Height,
                    description.AudioChannels, description.AudioSampleRate, table.SampleCount, trackMatrix, packetIndex,
                    language, trackDates, mediaDates, trackMetadata, description.ColorDescriptions,
                    Mp4RecoveryGroupParser.Parse(sampleBoxes, table.SampleCount, options, cancellationToken)));
                tables.Add(table);
            }
            if (tracks.Count == 0)
            {
                throw new InvalidDataException("The MP4 movie has no tracks.");
            }
            Mp4MetadataParser metadataParser = new(metadata, options, budget);
            Mp4Movie result = new(timeBase, duration, movieDates, movieMatrix, tracks.ToArray(), tables.ToArray(), metadataParser.Parse(movie, "moov"), fragmentDefaults is not null);
            if (fragmentDefaults is Mp4Box defaults)
            {
                Mp4FragmentIndexParser.Apply(result, defaults, fragments, dataRanges, options, budget, cancellationToken);
            }
            else if (fragments.Count != 0)
            {
                throw new InvalidDataException("MP4 movie fragments require a movie extends box.");
            }
            return result;
        }

        private static (TimeBase, MediaDuration?, Mp4HeaderDates) ReadTimeHeader(Mp4Box box, int minimumV0, int minimumV1, DateTimeKind calendarKind)
        {
            byte version = Version(box.Payload.Span);
            Mp4Binary.Range(box.Payload.Span, 0, version == 0 ? minimumV0 : minimumV1);
            uint scale = Mp4Binary.UInt32(box.Payload.Span, version == 0 ? 12 : 20);
            if (scale == 0)
            {
                throw new InvalidDataException($"The MP4 '{box.Type}' time scale is zero.");
            }
            if (scale > int.MaxValue)
            {
                throw new NotSupportedException("MP4 time scales above the signed 32-bit range are not supported.");
            }
            TimeBase timeBase = new(1, (int)scale);
            return (timeBase, ReadDuration(box.Payload.Span, version == 0 ? 16 : 24, version, timeBase),
                Mp4HeaderDateParser.Read(box.Payload.Span, calendarKind));
        }

        private static MediaDuration? ReadDuration(ReadOnlySpan<byte> data, int offset, byte version, TimeBase timeBase)
        {
            ulong value = version == 0 ? Mp4Binary.UInt32(data, offset) : Mp4Binary.UInt64(data, offset);
            if (value == (version == 0 ? uint.MaxValue : ulong.MaxValue))
            {
                return null;
            }
            return new MediaDuration(Mp4Binary.Offset64(value), timeBase);
        }

        private static byte Version(ReadOnlySpan<byte> data, bool allowFlags = false)
        {
            byte version = Mp4Binary.Range(data, 0, 1)[0];
            if (version > 1)
            {
                throw new NotSupportedException("The MP4 header version is not supported.");
            }
            Mp4Binary.FullBox(data, version, allowFlags);
            return version;
        }

        private static void ValidateDataReference(Mp4BoxCollection mediaInfo, Mp4ParseBudget budget)
        {
            Mp4BoxCollection information = new(mediaInfo.Required("dinf").Payload, budget);
            ReadOnlyMemory<byte> reference = information.Required("dref").Payload;
            Mp4Binary.FullBox(reference.Span);
            if (Mp4Binary.UInt32(reference.Span, 4) != 1)
            {
                throw new NotSupportedException("MP4 requires one self-contained data reference.");
            }
            Mp4BoxCollection entries = new(reference[8..], budget);
            if (entries.Boxes.Count != 1 || entries.Boxes[0].Type is not ("url " or "alis") ||
                Mp4Binary.UInt32(entries.Boxes[0].Payload.Span, 0) != 1)
            {
                throw new NotSupportedException("External MP4 data references are not supported.");
            }
        }

        private static IReadOnlyList<Mp4Edit> ReadEdits(Mp4BoxCollection track, TimeBase movieTimeBase,
            Mp4ReadOptions options, Mp4ParseBudget budget)
        {
            Mp4Box? editBox = track.Optional("edts");
            if (editBox is null)
            {
                return Array.Empty<Mp4Edit>();
            }
            Mp4BoxCollection children = new(editBox.Value.Payload, budget);
            ReadOnlyMemory<byte> payload = children.Required("elst").Payload;
            byte version = Version(payload.Span);
            Mp4Table table = new(payload, version == 0 ? 12 : 20, version);
            if (table.Count > options.MaxEditsPerTrack)
            {
                throw new NotSupportedException("The MP4 edit count exceeds the configured limit.");
            }
            Mp4Edit[] edits = new Mp4Edit[table.Count];
            for (int index = 0; index < edits.Length; index++)
            {
                ulong duration = version == 0 ? table.UInt32(index) : table.UInt64(index);
                long mediaTime = version == 0 ? table.Int32(index, 4) : unchecked((long)table.UInt64(index, 8));
                if (mediaTime < -1)
                {
                    throw new InvalidDataException("An MP4 edit media time is invalid.");
                }
                int rate = table.Int32(index, version == 0 ? 8 : 16);
                edits[index] = new Mp4Edit(new MediaDuration(Mp4Binary.Offset64(duration), movieTimeBase), mediaTime, rate);
            }
            return Array.AsReadOnly(edits);
        }
    }
}
