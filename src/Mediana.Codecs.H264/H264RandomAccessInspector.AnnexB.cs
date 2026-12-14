// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    public partial class H264RandomAccessInspector
    {
        // Annex B has no NAL lengths. Certifying an IDR requires finding every slice in this access unit.
        private async ValueTask<RandomAccessInspection> InspectAnnexBAsync(int size,
            Func<int, Memory<byte>, CancellationToken, ValueTask> read, WritableMediaBuffer headers,
            MediaBufferAllocator allocator, CancellationToken token)
        {
            if (size <= headers.Memory.Length)
            {
                await read(0, headers.Memory[..size], token).ConfigureAwait(false);
                return InspectHeaders(headers.Memory[..size], token);
            }

            using WritableMediaBuffer window = allocator.Allocate(HeaderWorkspaceBytes);
            int carried = 0;
            int written = 0;
            int unitStart = -1;
            int units = 0;
            for (int position = 0; position < size;)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(size - position, window.Memory.Length - carried);
                await read(position, window.Memory.Slice(carried, count), token).ConfigureAwait(false);
                position += count;
                ReadOnlySpan<byte> data = window.Span[..(carried + count)];
                while (!data.IsEmpty)
                {
                    int prefix = data.IndexOf(H264NalReader.StartCode);
                    int length = prefix >= 0 ? prefix : position == size ? data.Length : Math.Max(0, data.Length - 2);
                    if (unitStart < 0)
                    {
                        if (data[..length].ContainsAnyExcept((byte)0)) { return RandomAccessInspection.Inconclusive; }
                    }
                    else if (length != 0)
                    {
                        int type = (written == unitStart ? data[0] : headers.Span[unitStart]) & 31;
                        int keep = type is 1 or 5 or 19 ? Math.Min(length, SliceHeaderLookahead - (written - unitStart)) : length;
                        if (keep > headers.Memory.Length - written) { return RandomAccessInspection.Inconclusive; }
                        data[..keep].CopyTo(headers.Span[written..]);
                        written += keep;
                    }
                    data = data[length..];
                    if (prefix < 0) { break; }
                    if (written == unitStart || ++units > options.MaxNalsPerPacket ||
                        headers.Memory.Length - written < H264NalReader.StartCode.Length)
                    {
                        return RandomAccessInspection.Inconclusive;
                    }
                    H264NalReader.StartCode.CopyTo(headers.Span[written..]);
                    written += H264NalReader.StartCode.Length;
                    unitStart = written;
                    data = data[H264NalReader.StartCode.Length..];
                }
                carried = data.Length;
                data.CopyTo(window.Span);
            }
            return InspectHeaders(headers.Memory[..written], token);
        }
    }
}
