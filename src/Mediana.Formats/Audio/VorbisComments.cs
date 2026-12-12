// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Text;
using Mediana.Core.Metadata;

namespace Mediana.Formats.Audio
{
    /// <summary>Length-prefixed UTF-8 comments shared by Vorbis, Opus and FLAC.
    /// Codec signatures, framing and padding are handled by the enclosing format.</summary>
    public class VorbisComments
    {
        private VorbisComments(string vendor, List<MediaTag> tags)
        {
            Vendor = vendor;
            Tags = tags.AsReadOnly();
        }

        public string Vendor { get; }
        public IReadOnlyList<MediaTag> Tags { get; }

        internal static byte[] WriteSingle(ReadOnlySpan<byte> vendor, string comment)
        {
            int textBytes = Encoding.UTF8.GetByteCount(comment);
            byte[] data = new byte[checked(3 * sizeof(uint) + vendor.Length + textBytes)];
            Span<byte> bytes = data;
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)vendor.Length);
            vendor.CopyTo(bytes[sizeof(uint)..]);
            Span<byte> comments = bytes[(sizeof(uint) + vendor.Length)..];
            BinaryPrimitives.WriteUInt32LittleEndian(comments, 1);
            BinaryPrimitives.WriteUInt32LittleEndian(comments[sizeof(uint)..], (uint)textBytes);
            Encoding.UTF8.GetBytes(comment, comments[(2 * sizeof(uint))..]);
            return data;
        }

        public static VorbisComments Read(ReadOnlySpan<byte> data, out int consumed,
            int maximumTextBytes = int.MaxValue, int maximumComments = int.MaxValue,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            VorbisCommentReader reader = new(data, maximumTextBytes, maximumComments);
            List<MediaTag> tags = [];
            while (reader.TryRead(out VorbisComment comment, cancellationToken))
            {
                tags.Add(new("vorbis", comment.Name, comment.Value));
            }
            consumed = reader.ConsumedBytes;
            return new(reader.Vendor, tags);
        }
    }
}
