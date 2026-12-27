// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Riff;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private async ValueTask InitializeAsync(ContainerStreamSelection? selection, CancellationToken cancellationToken, bool declarationsOnly = false)
        {
            sourceLength = source.Length ?? throw new NotSupportedException("AVI indexing requires a known source length.");
            uint? declaredStreams = null;
            MediaDuration? declaredDuration = null;
            uint? extendedFrames = null;
            long position = 0;
            while (position < sourceLength)
            {
                AviChunk? topLevel = await ReadTopLevelChunkAsync(position, cancellationToken).ConfigureAwait(false);
                if (topLevel is not AviChunk riff) { break; }
                if (position != 0 && riff.Id == Junk)
                {
                    position = riff.Next;
                    continue;
                }
                if (riff.Id != Riff || await ReadListTypeAsync(riff, cancellationToken).ConfigureAwait(false) != (position == 0 ? Avi : Avix))
                {
                    throw new InvalidDataException("AVI requires an initial AVI RIFF followed by AVIX RIFF segments or JUNK chunks.");
                }
                AviChunk? movie = null;
                AviChunk? firstMovieChild = null;
                for (long offset = riff.Data + 4; offset < riff.End;)
                {
                    AviChunk chunk = await ReadChunkAsync(offset, riff.End, cancellationToken).ConfigureAwait(false);
                    if (chunk.Id == List)
                    {
                        (uint type, AviChunk? firstChild) = await ReadListHeaderAsync(chunk, true, cancellationToken).ConfigureAwait(false);
                        switch (type)
                        {
                            case Hdrl:
                                if (position != 0 || declaredStreams is not null) { throw new InvalidDataException("AVI has a duplicate or misplaced header list."); }
                                (declaredStreams, declaredDuration, extendedFrames) = await ReadHeadersAsync(chunk, cancellationToken).ConfigureAwait(false);
                                break;
                            case Movi:
                                if (declaredStreams is null || movie is not null) { throw new InvalidDataException("AVI requires headers and one movie list per RIFF segment."); }
                                firstMovieChild = firstChild;
                                movie = chunk;
                                movies.Add(chunk);
                                break;
                        }
                    }
                    else if (chunk.Id == Idx1)
                    {
                        if (movie is null) { throw new InvalidDataException("An AVI index precedes its movie list."); }
                        oldIndexes.Add((chunk, movie.Value, firstMovieChild));
                    }
                    offset = chunk.Next;
                }
                if (movie is null) { throw new InvalidDataException("An AVI RIFF segment has no movie list."); }
                position = riff.Next;
            }
            if (declaredStreams != tracks.Count || tracks.Count == 0) { throw new InvalidDataException("The AVI stream count disagrees with its stream lists."); }
            // In OpenDML, avih counts only the first RIFF. The video clock also avoids rounded microseconds per frame.
            if ((extendedFrames > 0 || movies.Count > 1) && tracks.FirstOrDefault(track => track.Stream.Kind == MediaKind.Video) is AviTrack video)
            {
                long frames = extendedFrames is > 0 ? extendedFrames.Value : video.DeclaredDuration.Value;
                if (frames > 0)
                {
                    declaredDuration = new(frames, video.Stream.TimeBase);
                }
            }
            if (selection is not null)
            {
                ApplySelection(selection);
            }
            if (!declarationsOnly)
            {
                await ReadIndexesAsync(cancellationToken).ConfigureAwait(false);
                await ConfigureTracksAsync(cancellationToken).ConfigureAwait(false);
            }
            PublishMetadata(declaredDuration, declarationsOnly);
        }

        private async ValueTask ConfigureTracksAsync(CancellationToken cancellationToken)
        {
            foreach (AviTrack track in tracks)
            {
                if (track.IndexPackets)
                {
                    await ConfigurePacketIndexAsync(track, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        private void PublishMetadata(MediaDuration? declaredDuration, bool declarationsOnly = false)
        {
            List<EncodedStreamInfo> streams = new(tracks.Count);
            List<ContainerStreamInfo> metadata = new(tracks.Count);
            foreach (AviTrack track in tracks)
            {
                TimeBase clock = track.Stream.TimeBase;
                streams.Add(track.Stream);
                FrameRate? rate = null;
                if (track.Stream.Kind == MediaKind.Video) { rate = new(clock.Denominator, clock.Numerator); }
                ContainerPacketIndexInfo? packetIndex = !declarationsOnly && track.IndexPackets
                    ? new(track.Packets.Count, track.PayloadBytes, new(track.Time - track.Start, clock)) : null;
                metadata.Add(new(track.Stream.StreamIndex, track.DeclaredDuration, packetIndex: packetIndex, averageFrameRate: rate));
            }
            Streams = streams.AsReadOnly();
            Info = new("avi", declaredDuration, streamInfo: metadata);
        }

        private void ApplySelection(ContainerStreamSelection selection)
        {
            int? selectedIndex = selection.Find(tracks.Select(track => track.Stream))?.StreamIndex;
            foreach (AviTrack track in tracks)
            {
                if (track.Stream.StreamIndex != selectedIndex || track.Stream.Kind != selection.Kind)
                {
                    track.LeaveUnselected(NativeFormat);
                }
            }
        }

        private async ValueTask ConfigurePacketIndexAsync(AviTrack track, CancellationToken cancellationToken)
        {
            switch (track.Stream.CodecId)
            {
                case Mpeg4VisualConfiguration.CodecId:
                    await ReadVisualClocksAsync(track, cancellationToken).ConfigureAwait(false);
                    break;
                case "h264":
                    AviAvcIndexBuilder builder = new(source, allocator, track, options.CoalesceAvcHeaders);
                    await builder.BuildAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case Mp3FrameHeader.CodecId:
                    await ReadMp3IndexAsync(track, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        private async ValueTask ReadTrackAsync(AviChunk list, CancellationToken cancellationToken)
        {
            if (CachedHeader(list.Data + ListTypeBytes, 1).IsEmpty)
            {
                await ReadHeaderPrefixAsync(list, TrackPrefixBytes, cancellationToken).ConfigureAwait(false);
            }
            (AviChunk header, AviChunk format, AviChunk? index, AviChunk? videoProperties) =
                await ReadTrackChunksAsync(list, cancellationToken).ConfigureAwait(false);
            (uint type, uint sampleSize, TimeBase clock, uint start, uint length) =
                await ReadStreamTimingAsync(header, cancellationToken).ConfigureAwait(false);
            VideoAspectRatioDescription? aspectRatio = type == 0x73646976 && videoProperties is AviChunk properties
                ? await ReadAspectRatioAsync(properties, cancellationToken).ConfigureAwait(false) : null;
            EncodedStreamInfo stream = await CreateTrackStreamAsync(format, type, sampleSize, clock, length,
                aspectRatio, cancellationToken).ConfigureAwait(false);
            AviTrack track = new(stream, sampleSize, start, length, new(allocator)) { Index = index };
            bool added = false;
            try { tracks.Add(track); added = true; }
            finally { if (!added) { track.Dispose(); } }
        }

        private async ValueTask<VideoAspectRatioDescription?> ReadAspectRatioAsync(AviChunk chunk, CancellationToken cancellationToken)
        {
            const int propertiesSize = 36;
            if (chunk.Length < propertiesSize)
            {
                throw new InvalidDataException("An AVI video properties header is truncated.");
            }
            await ReadHeaderAsync(chunk.Data, scratch.Memory[..propertiesSize], cancellationToken).ConfigureAwait(false);
            uint display = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[20..]);
            uint width = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[24..]);
            uint height = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[28..]);
            long numerator = (long)(display >> 16) * height;
            long denominator = (long)(display & 65535) * width;
            if (numerator == 0 || denominator == 0)
            {
                return null;
            }
            long a = numerator;
            long b = denominator;
            while (b != 0)
            {
                (a, b) = (b, a % b);
            }
            if (numerator / a > int.MaxValue || denominator / a > int.MaxValue)
            {
                throw new NotSupportedException("The reduced AVI sample aspect ratio exceeds the supported integer terms.");
            }
            return new(new((int)(numerator / a), (int)(denominator / a)));
        }
    }
}
