// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers;
using System.IO.Compression;

namespace Mediana.IO
{
    /// <summary>Decodes one zlib member into an independently owned, bounded array.
    /// Validates the member's end and checksum; bytes after that member are ignored.
    /// Temporary segments reserve at most the limit; the returned array is additional storage.</summary>
    public static class BoundedZLibDecoder
    {
        private const int StepBytes = 16 * 1024;

        public static byte[] Decode(ReadOnlySpan<byte> source, int maximumBytes, CancellationToken cancellationToken = default)
            => Decode(source, maximumBytes, out _, cancellationToken);

        /// <summary>Decodes one zlib member and reports its encoded length in the containing input.</summary>
        public static byte[] Decode(ReadOnlySpan<byte> source, int maximumBytes, out int encodedLength, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
            BoundedByteBuffer buffer = new(maximumBytes);
            encodedLength = Process(source, maximumBytes, buffer, out _, cancellationToken);
            return buffer.Complete(cancellationToken);
        }

        /// <summary>Validates and measures one zlib member without retaining its decoded bytes.</summary>
        public static int Measure(ReadOnlySpan<byte> source, int maximumBytes, out int decodedLength, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
            return Process(source, maximumBytes, null, out decodedLength, cancellationToken);
        }

        private static int Process(ReadOnlySpan<byte> source, int maximumBytes, BoundedByteBuffer? buffer,
            out int decodedLength, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            int sourceLength = source.Length;
            decodedLength = 0;
            using ZLibDecoder decoder = new();
            Span<byte> scratch = buffer is null ? stackalloc byte[StepBytes] : [];
            Span<byte> overflow = stackalloc byte[1];
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int remaining = maximumBytes - decodedLength;
                Span<byte> output = buffer is not null ? buffer.GetMemory().Span : scratch[..Math.Min(scratch.Length, remaining)];
                Span<byte> destination = output.IsEmpty ? overflow : output[..Math.Min(output.Length, StepBytes)];
                OperationStatus status = decoder.Decompress(source[..Math.Min(source.Length, StepBytes)], destination,
                    out int consumed, out int written);
                source = source[consumed..];
                if (written > remaining) { throw new InvalidDataException("The zlib stream exceeds the configured byte limit."); }
                if (written != 0) { buffer?.Advance(written); }
                decodedLength += written;
                switch (status)
                {
                    case OperationStatus.Done:
                        return sourceLength - source.Length;
                    case OperationStatus.NeedMoreData:
                        if (source.IsEmpty) { throw new InvalidDataException("Truncated zlib stream."); }
                        break;
                    case OperationStatus.DestinationTooSmall:
                        break;
                    case OperationStatus.InvalidData:
                        throw new InvalidDataException("Invalid zlib stream or checksum.");
                    default:
                        throw new InvalidOperationException("Unknown zlib decoder status.");
                }
            }
        }
    }
}
