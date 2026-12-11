// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Containers.Avi
{
    internal static class AviMuxHeaders
    {
        internal const int ChunkBytes = 8;
        internal const int IndexEntryBytes = 16;
        internal const int PrefixBytes = 224;
        private const int ListBytes = 12;
        private const int AviMainHeaderBytes = 56;
        private const int AviStreamHeaderBytes = 56;
        private const int BitmapHeaderBytes = 40;
        private const uint FileHasIndex = 0x10;
        private const uint IndexKeyFrame = 0x10;

        internal static void WritePrefix(Span<byte> bytes, VideoFormat format, TimeBase clock,
            uint riffSize, uint movieBytes, uint frames, uint largestPacket)
        {
            bytes.Clear();
            WriteChunk(bytes, "RIFF"u8, riffSize);
            "AVI "u8.CopyTo(bytes[ChunkBytes..]);
            bytes = bytes[ListBytes..];
            const int streamListSize = ListBytes + 2 * ChunkBytes + AviStreamHeaderBytes + BitmapHeaderBytes;
            WriteList(bytes, 4 + ChunkBytes + AviMainHeaderBytes + streamListSize, "hdrl"u8);
            bytes = bytes[ListBytes..];
            WriteChunk(bytes, "avih"u8, AviMainHeaderBytes);
            Span<byte> main = bytes.Slice(ChunkBytes, AviMainHeaderBytes);
            ulong microseconds = ((ulong)clock.Numerator * 1_000_000 + (uint)clock.Denominator / 2) / (uint)clock.Denominator;
            uint rate = (uint)Math.Min(uint.MaxValue, (ulong)largestPacket * (uint)clock.Denominator / (uint)clock.Numerator);
            UInt32(main, 0, microseconds is > 0 and <= uint.MaxValue ? (uint)microseconds : 0);
            UInt32(main, 4, rate);
            UInt32(main, 12, FileHasIndex);
            UInt32(main, 16, frames);
            UInt32(main, 24, 1);
            UInt32(main, 28, largestPacket);
            UInt32(main, 32, (uint)format.Width);
            UInt32(main, 36, (uint)format.Height);
            bytes = bytes[(ChunkBytes + AviMainHeaderBytes)..];

            WriteList(bytes, streamListSize - ChunkBytes, "strl"u8);
            bytes = bytes[ListBytes..];
            WriteChunk(bytes, "strh"u8, AviStreamHeaderBytes);
            Span<byte> track = bytes.Slice(ChunkBytes, AviStreamHeaderBytes);
            "vidsMJPG"u8.CopyTo(track);
            UInt32(track, 20, (uint)clock.Numerator);
            UInt32(track, 24, (uint)clock.Denominator);
            UInt32(track, 32, frames);
            UInt32(track, 36, largestPacket);
            UInt32(track, 40, uint.MaxValue);
            if (format.Width <= short.MaxValue && format.Height <= short.MaxValue)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(track[52..], (ushort)format.Width);
                BinaryPrimitives.WriteUInt16LittleEndian(track[54..], (ushort)format.Height);
            }
            bytes = bytes[(ChunkBytes + AviStreamHeaderBytes)..];
            WriteChunk(bytes, "strf"u8, BitmapHeaderBytes);
            Span<byte> bitmap = bytes.Slice(ChunkBytes, BitmapHeaderBytes);
            UInt32(bitmap, 0, BitmapHeaderBytes);
            UInt32(bitmap, 4, (uint)format.Width);
            UInt32(bitmap, 8, (uint)format.Height);
            BinaryPrimitives.WriteUInt16LittleEndian(bitmap[12..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(bitmap[14..], 24);
            "MJPG"u8.CopyTo(bitmap[16..]);
            UInt32(bitmap, 20, largestPacket);
            bytes = bytes[(ChunkBytes + BitmapHeaderBytes)..];
            WriteList(bytes, movieBytes + 4, "movi"u8);
        }

        internal static void WritePacketStart(Span<byte> bytes, uint size) => WriteChunk(bytes, "00dc"u8, size);
        internal static void WriteIndexStart(Span<byte> bytes, uint size) => WriteChunk(bytes, "idx1"u8, size);

        internal static void WriteIndexEntry(Span<byte> entry, uint chunkOffset, uint size)
        {
            "00dc"u8.CopyTo(entry);
            UInt32(entry, 4, IndexKeyFrame);
            UInt32(entry, 8, chunkOffset);
            UInt32(entry, 12, size);
        }

        private static void WriteList(Span<byte> bytes, uint size, ReadOnlySpan<byte> kind)
        {
            WriteChunk(bytes, "LIST"u8, size);
            kind.CopyTo(bytes[ChunkBytes..]);
        }

        private static void WriteChunk(Span<byte> bytes, ReadOnlySpan<byte> id, uint size)
        {
            id.CopyTo(bytes);
            UInt32(bytes, 4, size);
        }

        private static void UInt32(Span<byte> bytes, int offset, uint value) =>
            BinaryPrimitives.WriteUInt32LittleEndian(bytes[offset..], value);
    }
}
