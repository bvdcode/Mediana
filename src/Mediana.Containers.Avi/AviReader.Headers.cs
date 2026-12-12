// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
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
        private async ValueTask InitializeAsync(ContainerStreamSelection? selection, CancellationToken cancellationToken)
        {
            sourceLength = source.Length ?? throw new NotSupportedException("AVI indexing requires a known source length.");
            uint? declaredStreams = null;
            MediaDuration? declaredDuration = null;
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
                for (long offset = riff.Data + 4; offset < riff.End;)
                {
                    AviChunk chunk = await ReadChunkAsync(offset, riff.End, cancellationToken).ConfigureAwait(false);
                    if (chunk.Id == List)
                    {
                        uint type = await ReadListTypeAsync(chunk, cancellationToken).ConfigureAwait(false);
                        switch (type)
                        {
                            case Hdrl:
                                if (position != 0 || declaredStreams is not null) { throw new InvalidDataException("AVI has a duplicate or misplaced header list."); }
                                (declaredStreams, declaredDuration) = await ReadHeadersAsync(chunk, cancellationToken).ConfigureAwait(false);
                                break;
                            case Movi:
                                if (declaredStreams is null || movie is not null) { throw new InvalidDataException("AVI requires headers and one movie list per RIFF segment."); }
                                movie = chunk;
                                movies.Add(chunk);
                                break;
                        }
                    }
                    else if (chunk.Id == Idx1)
                    {
                        if (movie is null) { throw new InvalidDataException("An AVI index precedes its movie list."); }
                        oldIndexes.Add((chunk, movie.Value));
                    }
                    offset = chunk.Next;
                }
                if (movie is null) { throw new InvalidDataException("An AVI RIFF segment has no movie list."); }
                position = riff.Next;
            }
            if (declaredStreams != tracks.Count || tracks.Count == 0) { throw new InvalidDataException("The AVI stream count disagrees with its stream lists."); }
            if (selection is not null)
            {
                ApplySelection(selection);
            }
            bool indexed = false;
            foreach (AviTrack track in tracks)
            {
                if (track.IndexPackets && track.Index is AviChunk index)
                {
                    indexed = true;
                    await ReadOpenDmlIndexAsync(track, index, cancellationToken).ConfigureAwait(false);
                }
            }
            foreach ((AviChunk index, AviChunk movie) in oldIndexes)
            {
                indexed = true;
                await ReadOldIndexAsync(index, movie, cancellationToken).ConfigureAwait(false);
            }
            if (!indexed)
            {
                foreach (AviChunk movie in movies)
                {
                    await ScanMovieAsync(movie.Data + 4, movie.End, 0, cancellationToken).ConfigureAwait(false);
                }
            }
            List<EncodedStreamInfo> streams = new(tracks.Count);
            List<ContainerStreamInfo> metadata = new(tracks.Count);
            foreach (AviTrack track in tracks)
            {
                if (track.IndexPackets)
                {
                    await ConfigurePacketIndexAsync(track, cancellationToken).ConfigureAwait(false);
                }
                TimeBase clock = track.Stream.TimeBase;
                streams.Add(track.Stream);
                FrameRate? rate = null;
                if (track.Stream.Kind == MediaKind.Video) { rate = new(clock.Denominator, clock.Numerator); }
                ContainerPacketIndexInfo? packetIndex = track.IndexPackets
                    ? new(track.Packets.Count, track.PayloadBytes, new(track.Time - track.Start, clock)) : null;
                metadata.Add(new(track.Stream.StreamIndex, track.DeclaredDuration, packetIndex: packetIndex, averageFrameRate: rate));
            }
            Streams = streams.AsReadOnly();
            Info = new("avi", declaredDuration, streamInfo: metadata);
        }

        private void ApplySelection(ContainerStreamSelection selection)
        {
            int? selectedIndex = selection.StreamIndex ??
                tracks.FirstOrDefault(track => track.Stream.Kind == selection.Kind)?.Stream.StreamIndex;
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
                    AviAvcIndexBuilder builder = new(source, allocator, track);
                    await builder.BuildAsync(cancellationToken).ConfigureAwait(false);
                    break;
                case Mp3FrameHeader.CodecId:
                    await ReadMp3IndexAsync(track, cancellationToken).ConfigureAwait(false);
                    break;
            }
        }

        private async ValueTask<(uint Streams, MediaDuration? Duration)> ReadHeadersAsync(AviChunk header, CancellationToken cancellationToken)
        {
            uint? streams = null;
            MediaDuration? duration = null;
            for (long offset = header.Data + 4; offset < header.End;)
            {
                AviChunk chunk = await ReadChunkAsync(offset, header.End, cancellationToken).ConfigureAwait(false);
                if (chunk.Id == 0x68697661)
                {
                    if (streams is not null || chunk.Length < 56) { throw new InvalidDataException("The AVI main header is duplicated or truncated."); }
                    await source.ReadExactlyAtAsync(chunk.Data, scratch.Memory[..56], cancellationToken).ConfigureAwait(false);
                    uint microseconds = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span);
                    uint frames = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[16..]);
                    streams = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[24..]);
                    if (streams is 0 or > 100) { throw new NotSupportedException("AVI stream chunk names support up to 100 streams."); }
                    if (microseconds != 0) { duration = new(checked((long)microseconds * frames), new(1, 1_000_000)); }
                }
                else if (chunk.Id == List && await ReadListTypeAsync(chunk, cancellationToken).ConfigureAwait(false) == Strl)
                {
                    if (streams is null || tracks.Count >= streams) { throw new InvalidDataException("An AVI stream list exceeds the main header declaration."); }
                    await ReadTrackAsync(chunk, cancellationToken).ConfigureAwait(false);
                }
                offset = chunk.Next;
            }
            return (streams ?? throw new InvalidDataException("The AVI main header is missing."), duration);
        }

        private async ValueTask ReadTrackAsync(AviChunk list, CancellationToken cancellationToken)
        {
            AviChunk? header = null;
            AviChunk? format = null;
            AviChunk? index = null;
            AviChunk? videoProperties = null;
            for (long offset = list.Data + 4; offset < list.End;)
            {
                AviChunk chunk = await ReadChunkAsync(offset, list.End, cancellationToken).ConfigureAwait(false);
                switch (chunk.Id)
                {
                    case 0x68727473:
                        if (header is not null || format is not null) { throw new InvalidDataException("The AVI stream header is duplicated or follows its format."); }
                        header = chunk;
                        break;
                    case 0x66727473:
                        if (header is null || format is not null) { throw new InvalidDataException("The AVI stream format is duplicated or precedes its header."); }
                        format = chunk;
                        break;
                    case 0x78646e69:
                        if (index is not null) { throw new InvalidDataException("An AVI stream has multiple OpenDML indexes."); }
                        index = chunk;
                        break;
                    case 0x70727076:
                        if (videoProperties is not null) { throw new InvalidDataException("An AVI stream has multiple video properties headers."); }
                        videoProperties = chunk;
                        break;
                }
                offset = chunk.Next;
            }
            if (header is null || format is null || header.Value.Length < 56 || format.Value.Length > int.MaxValue || format.Value.Length == 0)
            {
                throw new InvalidDataException("An AVI stream requires a complete stream header and format.");
            }
            await source.ReadExactlyAtAsync(header.Value.Data, scratch.Memory[..56], cancellationToken).ConfigureAwait(false);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span);
            uint scale = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[20..]);
            uint rate = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[24..]);
            uint start = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[28..]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[32..]);
            uint sampleSize = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[44..]);
            if (scale == 0 || rate == 0) { throw new InvalidDataException("An AVI stream requires a positive rational clock."); }
            uint a = scale;
            uint b = rate;
            while (b != 0) { (a, b) = (b, a % b); }
            if (scale / a > int.MaxValue || rate / a > int.MaxValue) { throw new NotSupportedException("The reduced AVI clock exceeds the supported rational terms."); }
            TimeBase clock = new((int)(scale / a), (int)(rate / a));
            VideoAspectRatioDescription? aspectRatio = type == 0x73646976 && videoProperties is AviChunk properties
                ? await ReadAspectRatioAsync(properties, cancellationToken).ConfigureAwait(false) : null;
            using WritableMediaBuffer storage = allocator.Allocate((int)format.Value.Length);
            await source.ReadExactlyAtAsync(format.Value.Data, storage.Memory, cancellationToken).ConfigureAwait(false);
            EncodedStreamInfo stream = CreateStream(type, sampleSize, clock, length, storage.Span, aspectRatio);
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
            await source.ReadExactlyAtAsync(chunk.Data, scratch.Memory[..propertiesSize], cancellationToken).ConfigureAwait(false);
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

        private EncodedStreamInfo CreateStream(uint type, uint sampleSize, TimeBase clock, uint length, ReadOnlySpan<byte> format,
            VideoAspectRatioDescription? aspectRatio)
        {
            MediaDuration duration = new(length, clock);
            int streamIndex = tracks.Count;
            switch (type)
            {
                case 0x73646976:
                    if (!BitmapInfoHeader.TryRead(format, out BitmapInfoHeader bitmap))
                    {
                        throw new InvalidDataException("An AVI video stream requires a complete bitmap header.");
                    }
                    int bitmapSize = bitmap.DeclaredSize;
                    uint compression = bitmap.Compression;
                    if (IsAvcCompression(compression))
                    {
                        if (sampleSize != 0)
                        {
                            throw new InvalidDataException("AVI AVC video requires one variable-size sample per chunk.");
                        }
                        return new(streamIndex, MediaKind.Video, "h264", StreamFormats.AvcAnnexBAccessUnit, clock,
                            ReadAvcExtra(format, bitmapSize), VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio);
                    }
                    if (compression == 0x47504a4d)
                    {
                        return new(streamIndex, MediaKind.Video, "mjpeg", StreamFormats.Mjpeg, clock,
                            displayMatrix: VideoDisplayMatrix.Identity, codedDuration: duration, aspectRatioDescription: aspectRatio);
                    }
                    const uint Vp80 = 0x30385056;
                    const uint Vp90 = 0x30395056;
                    if (compression is Vp80 or Vp90)
                    {
                        if (sampleSize != 0)
                        {
                            throw new InvalidDataException("AVI VPx video requires one variable-size sample per chunk.");
                        }
                        (string codec, EncodedStreamFormat packetFormat) = compression switch
                        {
                            Vp80 => ("vp8", StreamFormats.Vp8),
                            Vp90 => ("vp9", StreamFormats.Vp9),
                            _ => throw new InvalidOperationException()
                        };
                        return new(streamIndex, MediaKind.Video, codec, packetFormat, clock,
                            displayMatrix: VideoDisplayMatrix.Identity, codedDuration: duration, aspectRatioDescription: aspectRatio);
                    }
                    if (compression == 0x64737664)
                    {
                        return new(streamIndex, MediaKind.Video, DvFrameHeader.CodecId, StreamFormats.Dv, clock,
                            displayMatrix: VideoDisplayMatrix.Identity, codedDuration: duration, aspectRatioDescription: aspectRatio);
                    }
                    if (Ffv1StreamConfiguration.IsBitmapCompression(compression))
                    {
                        int width = bitmap.Width;
                        int height = bitmap.Height;
                        if (width <= 0 || height <= 0)
                        {
                            throw new InvalidDataException("An AVI FFV1 stream requires positive dimensions.");
                        }
                        return new(streamIndex, MediaKind.Video, Ffv1StreamConfiguration.CodecId, StreamFormats.Ffv1, clock,
                            Ffv1StreamConfiguration.Write(width, height, format[BitmapInfoHeader.Size..]), VideoDisplayMatrix.Identity, duration,
                            aspectRatioDescription: aspectRatio);
                    }
                    if (CreateIntraBitmapVideoStream(streamIndex, sampleSize, clock, duration, format, aspectRatio, compression) is EncodedStreamInfo intra)
                    {
                        return intra;
                    }
                    if (compression is 0x34504d46 or 0x58564944 or 0x30355844 or 0x44495658 or 0x64697678 or 0x5634504d or 0x7634706d or 0x32564933)
                    {
                        ReadOnlySpan<byte> extension = format[bitmapSize..];
                        ReadOnlySpan<byte> configuration = extension.ContainsAnyExcept((byte)0) ? extension : [];
                        return new(streamIndex, MediaKind.Video, Mpeg4VisualConfiguration.CodecId, StreamFormats.Mpeg4Visual, clock,
                            configuration, VideoDisplayMatrix.Identity, duration,
                            aspectRatioDescription: aspectRatio)
                        {
                            CodecFourCc = compression
                        };
                    }
                    if (compression is 0x3334504d or 0x33564944 or 0x32564d57)
                    {
                        int width = BinaryPrimitives.ReadInt32LittleEndian(format[4..]);
                        int height = BinaryPrimitives.ReadInt32LittleEndian(format[8..]);
                        if (width <= 0 || height <= 0)
                        {
                            throw new InvalidDataException("An AVI Microsoft MPEG-4 stream requires positive dimensions.");
                        }
                        MicrosoftMpeg4Configuration config = new(width, height, format[BitmapInfoHeader.Size..].ToArray());
                        (string codec, EncodedStreamFormat packetFormat) = compression switch
                        {
                            0x3334504d or 0x33564944 => (MicrosoftMpeg4Configuration.Version3CodecId, StreamFormats.MicrosoftMpeg4V3),
                            0x32564d57 => (MicrosoftMpeg4Configuration.Wmv2CodecId, StreamFormats.Wmv2),
                            _ => throw new InvalidOperationException()
                        };
                        return new(streamIndex, MediaKind.Video, codec, packetFormat, clock, config.Write(),
                            VideoDisplayMatrix.Identity, duration, aspectRatioDescription: aspectRatio);
                    }
                    return new(streamIndex, MediaKind.Video, NativeId(compression), NativeFormat, clock, format, codedDuration: duration,
                        aspectRatioDescription: aspectRatio);
                case 0x73647561:
                    if (format.Length < 16) { throw new InvalidDataException("An AVI audio stream requires a complete WAVE format."); }
                    if (BinaryPrimitives.ReadUInt16LittleEndian(format) == 0x55)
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
                    return new(streamIndex, MediaKind.Audio, $"avi.wave-{BinaryPrimitives.ReadUInt16LittleEndian(format):x4}", NativeFormat,
                        clock, format, codedDuration: duration);
                default:
                    return new(streamIndex, MediaKind.Data, NativeId(type), NativeFormat, clock, format, codedDuration: duration);
            }
        }

        private static ReadOnlySpan<byte> ReadAvcExtra(ReadOnlySpan<byte> format, int bitmapSize)
        {
            int end = bitmapSize > BitmapInfoHeader.Size ? bitmapSize : format.Length;
            if (end != format.Length && (end % 2 == 0 || format.Length - end != 1 || format[end] != 0))
            {
                throw new InvalidDataException("The AVI AVC bitmap header has unexpected data after its declared size.");
            }
            return format[BitmapInfoHeader.Size..end];
        }

        private static bool IsAvcCompression(uint compression)
        {
            Span<byte> tag = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(tag, compression);
            for (int index = 0; index < tag.Length; index++)
            {
                if (tag[index] is >= (byte)'a' and <= (byte)'z') { tag[index] -= (byte)('a' - 'A'); }
            }
            return tag.SequenceEqual("H264"u8) || tag.SequenceEqual("X264"u8) ||
                tag.SequenceEqual("AVC1"u8) || tag.SequenceEqual("DAVC"u8);
        }

        private static string NativeId(uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            foreach (byte item in bytes)
            {
                if (item < 32 || item > 126) { return $"avi.fourcc-{value:x8}"; }
            }
            return "avi." + Encoding.ASCII.GetString(bytes);
        }

        private static EncodedStreamFormat NativeFormat { get; } = new("avi.stream-format", "avi.chunk", EncodedPacketBoundary.ArbitraryBytes);
    }
}
