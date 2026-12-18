// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Text;
using Mediana.Formats.Metadata;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Mp4
{
    internal static class Mp4ClassicHeader
    {
        internal static readonly TimeBase MovieClock = new(1, 1000000);

        public static void Write(Mp4BoxWriter writer, IReadOnlyList<Mp4ClassicTrack> tracks, long payloadOffset, long payloadBytes,
            bool quickTime, CancellationToken token, long? presentationOrigin = null)
        {
            if (quickTime)
            {
                writer.Box("ftyp", "qt  \0\0\0\0qt  "u8);
            }
            else if (tracks.Any(track => Mp4VideoTrackDefinition.IsAv1(track.Definition)))
            {
                int type = writer.Begin("ftyp");
                writer.Bytes("isom\0\0\u0002\0isomiso2iso6mp41av01"u8);
                if (tracks.Any(track => track.Definition.Stream.CodecId == "h264")) { writer.Bytes("avc1"u8); }
                writer.End(type);
            }
            else
            {
                writer.Box("ftyp", "isom\0\0\u0002\0isomiso2avc1mp41"u8);
            }
            int movie = writer.Begin("moov");
            int header = writer.Full("mvhd", 1u << 24);
            writer.Zeros(16);
            writer.UInt32((uint)MovieClock.Denominator);
            long origin = presentationOrigin ?? Math.Min(0, tracks.Min(track => track.MovieTicks(track.Start)));
            writer.UInt64(checked((ulong)(tracks.Max(track => track.MovieTicks(track.End)) - origin)));
            writer.UInt32(1 << 16);
            writer.UInt16(1 << 8);
            writer.Zeros(10);
            Mp4EncodedFragmentInitialization.Matrix(writer, VideoDisplayMatrix.Identity);
            writer.Zeros(24);
            writer.UInt32(tracks.Max(track => track.Definition.TrackId) + 1);
            writer.End(header);
            foreach (Mp4ClassicTrack track in tracks)
            {
                token.ThrowIfCancellationRequested();
                WriteTrack(writer, track, payloadOffset, origin, token);
            }
            writer.End(movie);
            writer.UInt32(1);
            writer.Bytes("mdat"u8);
            writer.UInt64(checked((ulong)payloadBytes + 16));
        }

        private static void WriteTrack(Mp4BoxWriter writer, Mp4ClassicTrack track, long payloadOffset, long origin, CancellationToken token)
        {
            Mp4TrackDefinition definition = track.Definition;
            long start = checked(track.MovieTicks(track.Start) - origin);
            long end = checked(track.MovieTicks(track.End) - origin);
            if (end <= start || track.MediaStart < 0) { throw new InvalidDataException("The MP4 track presentation interval is invalid."); }
            int trak = writer.Begin("trak");
            int tkhd = writer.Full("tkhd", (1u << 24) | 7);
            writer.Zeros(16);
            writer.UInt32(definition.TrackId);
            writer.UInt32(0);
            writer.UInt64((ulong)end);
            writer.Zeros(12);
            writer.UInt16(definition.Stream.Kind == MediaKind.Audio ? (ushort)256 : (ushort)0);
            writer.Zeros(2);
            Mp4EncodedFragmentInitialization.Matrix(writer, definition.Stream.DisplayMatrix ?? VideoDisplayMatrix.Identity);
            definition.WritePresentationSize(writer);
            writer.End(tkhd);

            int edits = writer.Begin("edts");
            int list = writer.Full("elst", 1u << 24);
            writer.UInt32(start == 0 ? 1u : 2u);
            if (start != 0)
            {
                writer.UInt64((ulong)start);
                writer.UInt64(ulong.MaxValue);
                writer.UInt32(1 << 16);
            }
            writer.UInt64((ulong)(end - start));
            writer.UInt64((ulong)track.MediaStart);
            writer.UInt32(1 << 16);
            writer.End(list);
            writer.End(edits);

            int mdia = writer.Begin("mdia");
            int mdhd = writer.Full("mdhd", 1u << 24);
            writer.Zeros(16);
            writer.UInt32((uint)track.Clock.Denominator);
            writer.UInt64(checked((ulong)track.MediaDuration));
            string language = track.Language ?? "und";
            bool packable = language.Length == 3 && language.All(character => character is >= 'a' and <= 'z');
            ushort code = packable ? (ushort)(((language[0] - 96) << 10) | ((language[1] - 96) << 5) | (language[2] - 96)) : (ushort)0x55c4;
            writer.UInt16(code);
            writer.UInt16(0);
            writer.End(mdhd);
            if (!packable && Bcp47LanguageTag.IsWellFormed(language))
            {
                int extended = writer.Full("elng");
                writer.Bytes(Encoding.ASCII.GetBytes(language));
                writer.Byte(0);
                writer.End(extended);
            }
            Mp4EncodedFragmentInitialization.WriteHandler(writer, definition);
            Mp4EncodedFragmentInitialization.WriteMediaInfo(writer, definition, output => track.WriteTables(output, payloadOffset, token));
            writer.End(mdia);
            writer.End(trak);
        }
    }
}
