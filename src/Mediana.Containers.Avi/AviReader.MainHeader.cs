// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Timing;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private const uint Odml = 0x6c6d646f;
        private const uint Dmlh = 0x686c6d64;

        private async ValueTask<(uint Streams, MediaDuration? Duration, uint? ExtendedFrames)> ReadHeadersAsync(AviChunk header, CancellationToken cancellationToken)
        {
            await ReadHeaderPrefixAsync(header, HeaderPrefixBytes, cancellationToken).ConfigureAwait(false);
            uint? streams = null;
            MediaDuration? duration = null;
            uint? extendedFrames = null;
            for (long offset = header.Data + 4; offset < header.End;)
            {
                AviChunk chunk = await ReadChunkAsync(offset, header.End, cancellationToken).ConfigureAwait(false);
                if (chunk.Id == 0x68697661)
                {
                    if (streams is not null || chunk.Length < MainHeaderBytes) { throw new InvalidDataException("The AVI main header is duplicated or truncated."); }
                    await ReadHeaderAsync(chunk.Data, scratch.Memory[..MainHeaderBytes], cancellationToken).ConfigureAwait(false);
                    uint microseconds = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span);
                    uint frames = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[16..]);
                    streams = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span[24..]);
                    if (streams is 0 or > 100) { throw new NotSupportedException("AVI stream chunk names support up to 100 streams."); }
                    if (microseconds != 0) { duration = new(checked((long)microseconds * frames), new(1, 1_000_000)); }
                }
                else if (chunk.Id == List)
                {
                    switch (await ReadListTypeAsync(chunk, cancellationToken).ConfigureAwait(false))
                    {
                        case Strl:
                            if (streams is null || tracks.Count >= streams) { throw new InvalidDataException("An AVI stream list exceeds the main header declaration."); }
                            await ReadTrackAsync(chunk, cancellationToken).ConfigureAwait(false);
                            break;
                        case Odml:
                            extendedFrames = await ReadExtendedFramesAsync(chunk, extendedFrames, cancellationToken).ConfigureAwait(false);
                            break;
                    }
                }
                offset = chunk.Next;
            }
            headerPrefix = default;
            return (streams ?? throw new InvalidDataException("The AVI main header is missing."), duration, extendedFrames);
        }

        private async ValueTask<uint?> ReadExtendedFramesAsync(AviChunk list, uint? frames, CancellationToken token)
        {
            for (long offset = list.Data + ListTypeBytes; offset < list.End;)
            {
                AviChunk chunk = await ReadChunkAsync(offset, list.End, token).ConfigureAwait(false);
                if (chunk.Id == Dmlh)
                {
                    if (frames.HasValue || chunk.Length < sizeof(uint))
                    {
                        throw new InvalidDataException("The OpenDML extended AVI header is duplicated or truncated.");
                    }
                    await ReadHeaderAsync(chunk.Data, scratch.Memory[..sizeof(uint)], token).ConfigureAwait(false);
                    frames = BinaryPrimitives.ReadUInt32LittleEndian(scratch.Span);
                }
                offset = chunk.Next;
            }
            return frames;
        }
    }
}
