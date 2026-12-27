// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Mp4
{
    internal class Mp4TrackParser(ReadOnlyMemory<byte> metadata, Mp4ReadOptions options, Mp4ParseBudget budget,
        bool quickTime, DateTimeKind calendarKind, TimeBase movieTimeBase, VideoDisplayMatrix movieMatrix,
        IReadOnlyList<Mp4DataRange> dataRanges, Mp4SampleDescriptionParser descriptions, bool fragmented,
        HashSet<uint> trackIds)
    {
        internal (Mp4TrackInfo Track, IMp4SampleIndex Table, int? SelectedIndex) Parse(Mp4Box trackBox,
            int streamIndex, int? selectedIndex, ContainerStreamSelection? selection, CancellationToken cancellationToken)
        {
            Mp4BoxCollection track = new(trackBox.Payload, budget);
            ReadOnlyMemory<byte> trackHeader = track.Required("tkhd").Payload;
            byte version = Mp4MovieParser.Version(trackHeader.Span, allowFlags: true);
            Mp4Binary.Range(trackHeader.Span, 0, version == 0 ? 84 : 96);
            Mp4HeaderDates trackDates = Mp4HeaderDateParser.Read(trackHeader.Span, calendarKind);
            uint trackId = Mp4Binary.UInt32(trackHeader.Span, version == 0 ? 12 : 20);
            if (trackId == 0 || !trackIds.Add(trackId))
            {
                throw new InvalidDataException("MP4 track identifiers must be nonzero and unique.");
            }
            MediaDuration? presentationDuration = Mp4MovieParser.ReadDuration(trackHeader.Span,
                version == 0 ? 20 : 28, version, movieTimeBase);
            VideoDisplayMatrix trackMatrix = Mp4DisplayMatrixParser.Read(trackHeader.Span, version == 0 ? 40 : 52);
            Mp4BoxCollection media = new(track.Required("mdia").Payload, budget);
            Mp4Box mediaHeader = media.Required("mdhd");
            (TimeBase trackTimeBase, MediaDuration? mediaDuration, Mp4HeaderDates mediaDates) =
                Mp4MovieParser.ReadTimeHeader(mediaHeader, 24, 36, calendarKind);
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
            if (selection?.Kind == kind)
            {
                selectedIndex ??= streamIndex;
            }
            bool configure = selection is null || (selection.Kind == kind && selectedIndex == streamIndex);
            Mp4BoxCollection mediaInfo = new(media.Required("minf").Payload, budget);
            Mp4MovieParser.ValidateDataReference(mediaInfo, budget);
            Mp4BoxCollection sampleBoxes = new(mediaInfo.Required("stbl").Payload, budget);
            Mp4SampleDescription description = descriptions.Parse(sampleBoxes.Required("stsd"), kind, streamIndex, configure, selection is null);
            if (description.Configuration.Length > options.MaxCodecConfigurationBytes)
            {
                throw new NotSupportedException("The MP4 codec configuration exceeds the configured limit.");
            }
            int pcmFrameBytes = 0;
            if (description.PcmFrameBytes > 0 && trackTimeBase.Denominator == description.AudioSampleRate && !fragmented)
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
            IReadOnlyList<Mp4Edit> edits = Mp4MovieParser.ReadEdits(track, movieTimeBase, options, budget);
            Mp4MetadataScope trackMetadata = new Mp4MetadataParser(metadata, options, budget).Parse(track, "trak", media);
            Mp4TrackInfo result = new(trackId, stream, description.SampleEntry, mediaDuration,
                presentationDuration, edits, description.Width, description.Height,
                description.AudioChannels, description.AudioSampleRate, table.SampleCount, trackMatrix, packetIndex,
                language, trackDates, mediaDates, trackMetadata, description.ColorDescriptions,
                Mp4RecoveryGroupParser.Parse(sampleBoxes, table.SampleCount, options, cancellationToken));
            return (result, table, selectedIndex);
        }
    }
}
