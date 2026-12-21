// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Formats.Riff;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private const int MainHeaderBytes = 56;
        private const int StreamHeaderFieldsBytes = 48; // Through dwSampleSize, before rcFrame.
        private const int StreamHeaderBytes = StreamHeaderFieldsBytes + 4 * sizeof(short);
        private const int ListTypeBytes = 4;
        // strh, strf with a bitmap header and the following chunk key and size.
        private const int TrackPrefixBytes = 3 * AviChunk.HeaderBytes + StreamHeaderBytes + BitmapInfoHeader.Size;
        private const int HeaderPrefixBytes = 2 * AviChunk.HeaderBytes + MainHeaderBytes + ListTypeBytes + TrackPrefixBytes;
        private ReadOnlyMemory<byte> headerPrefix;
        private long headerStart;

        private ValueTask ReadStreamHeaderFieldsAsync(AviChunk header, CancellationToken token)
        {
            if (header.Length < StreamHeaderBytes)
            {
                if (header.Length != StreamHeaderFieldsBytes || !options.ValidationMode.AllowsRecovery())
                {
                    throw new InvalidDataException("The AVI stream header is truncated.");
                }
                options.WarningHandler?.Invoke($"AVI stream {tracks.Count} uses a {StreamHeaderFieldsBytes}-byte strh without rcFrame.");
            }
            return ReadHeaderAsync(header.Data, scratch.Memory[..StreamHeaderFieldsBytes], token);
        }

        private async ValueTask ReadHeaderPrefixAsync(AviChunk list, int count, CancellationToken token)
        {
            headerStart = list.Data + ListTypeBytes;
            int size = (int)Math.Min(list.End - headerStart, count);
            Memory<byte> prefix = scratch.Memory[^size..];
            await source.ReadRequiredAtAsync(headerStart, prefix, token).ConfigureAwait(false);
            headerPrefix = prefix;
        }

        private ReadOnlyMemory<byte> CachedHeader(long position, int count)
        {
            long relative = position - headerStart;
            if ((ulong)relative >= (uint)headerPrefix.Length) { return default; }
            return headerPrefix.Slice((int)relative, Math.Min(count, headerPrefix.Length - (int)relative));
        }

        private ValueTask ReadHeaderAsync(long position, Memory<byte> target, CancellationToken token)
        {
            if (!headerPrefix.IsEmpty)
            {
                token.ThrowIfCancellationRequested();
                ReadOnlyMemory<byte> cached = CachedHeader(position, target.Length);
                cached.CopyTo(target);
                if (cached.Length == target.Length) { return ValueTask.CompletedTask; }
                position += cached.Length;
                target = target[cached.Length..];
            }
            return source.ReadRequiredAtAsync(position, target, token);
        }
    }
}
