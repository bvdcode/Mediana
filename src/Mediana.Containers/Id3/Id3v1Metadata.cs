// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Globalization;
using System.Text;
using Mediana.Core.Metadata;

namespace Mediana.Containers.Id3
{
    internal readonly record struct Id3v1Metadata(string Title, string Artist, string Album, string Year, string Comment,
        byte? Track, byte Genre)
    {
        public const int EncodedBytes = 128;

        public static bool HasSignature(ReadOnlySpan<byte> data) => data.StartsWith("TAG"u8);

        public static Id3v1Metadata Read(ReadOnlySpan<byte> data)
        {
            if (data.Length != EncodedBytes || !HasSignature(data))
            {
                throw new InvalidDataException("An ID3v1 tag must contain the TAG signature and 128 bytes.");
            }
            bool hasTrack = data[125] == 0 && data[126] != 0;
            return new Id3v1Metadata(Text(data.Slice(3, 30)), Text(data.Slice(33, 30)), Text(data.Slice(63, 30)),
                Text(data.Slice(93, 4)), Text(data.Slice(97, hasTrack ? 28 : 30)), hasTrack ? data[126] : null, data[127]);
        }

        public IEnumerable<MediaTag> GetTags()
        {
            if (Title.Length != 0) { yield return new MediaTag("id3v1", "title", Title); }
            if (Artist.Length != 0) { yield return new MediaTag("id3v1", "artist", Artist); }
            if (Album.Length != 0) { yield return new MediaTag("id3v1", "album", Album); }
            if (Year.Length != 0) { yield return new MediaTag("id3v1", "year", Year); }
            if (Comment.Length != 0) { yield return new MediaTag("id3v1", "comment", Comment); }
            if (Track is byte track) { yield return new MediaTag("id3v1", "track", track.ToString(CultureInfo.InvariantCulture)); }
            yield return new MediaTag("id3v1", "genre", Genre.ToString(CultureInfo.InvariantCulture));
        }

        private static string Text(ReadOnlySpan<byte> data) => Encoding.Latin1.GetString(data).TrimEnd('\0', ' ');
    }
}
