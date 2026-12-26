// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private async ValueTask<(AviChunk Header, AviChunk Format, AviChunk? Index, AviChunk? VideoProperties)> ReadTrackChunksAsync(
            AviChunk list, CancellationToken cancellationToken)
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
            if (header is not AviChunk completeHeader || format is not AviChunk completeFormat ||
                completeFormat.Length is 0 or > int.MaxValue)
            {
                throw new InvalidDataException("An AVI stream requires a complete stream header and format.");
            }
            return (completeHeader, completeFormat, index, videoProperties);
        }

        private async ValueTask<(uint Type, uint SampleSize, TimeBase Clock, uint Start, uint Length)> ReadStreamTimingAsync(
            AviChunk header, CancellationToken cancellationToken)
        {
            await ReadStreamHeaderFieldsAsync(header, cancellationToken).ConfigureAwait(false);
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
            return (type, sampleSize, new((int)(scale / a), (int)(rate / a)), start, length);
        }

        private async ValueTask<EncodedStreamInfo> CreateTrackStreamAsync(AviChunk format, uint type, uint sampleSize,
            TimeBase clock, uint length, VideoAspectRatioDescription? aspectRatio, CancellationToken cancellationToken)
        {
            int formatSize = (int)format.Length;
            ReadOnlyMemory<byte> bytes = CachedHeader(format.Data, formatSize);
            using WritableMediaBuffer? storage = bytes.Length == formatSize ? null : allocator.AllocateForOverwrite(formatSize);
            if (storage is not null)
            {
                await ReadHeaderAsync(format.Data, storage.Memory, cancellationToken).ConfigureAwait(false);
                bytes = storage.Memory;
            }
            return CreateStream(type, sampleSize, clock, length, bytes.Span, aspectRatio);
        }
    }
}
