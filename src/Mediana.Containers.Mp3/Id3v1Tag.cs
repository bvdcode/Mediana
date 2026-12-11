// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers.Id3;

namespace Mediana.Containers.Mp3
{
    /// <summary>Trailing ID3v1 fields interpreted as Latin-1, available after reading EOF.
    /// Kept separate from ID3v2 text; the format declares no character encoding.</summary>
    public record Id3v1Tag(string Title, string Artist, string Album, string Year, string Comment, byte? Track, byte Genre)
    {
        internal static Id3v1Tag Read(ReadOnlySpan<byte> data)
        {
            Id3v1Metadata tag = Id3v1Metadata.Read(data);
            return new Id3v1Tag(tag.Title, tag.Artist, tag.Album, tag.Year, tag.Comment, tag.Track, tag.Genre);
        }
    }
}
