// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal class MpegProgramInput(IByteSource source, MediaBufferAllocator allocator)
        : SequentialInputWindow(source, allocator)
    {
        public ValueTask<int> ReadUnitAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> data = Available.Span;
            if (data.Length >= 6 && MpegProgramSyntax.ReadId(data) > 0xba)
            {
                int length = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
                if (length != 0 && length <= data.Length - 6) { return ValueTask.FromResult(length + 6); }
            }
            return ReadRemainingAsync(token);
        }

        private async ValueTask<int> ReadRemainingAsync(CancellationToken token)
        {
            if (Available.IsEmpty && !await FillAsync(1, token).ConfigureAwait(false)) { return 0; }
            await RequireHeaderAsync(4, token).ConfigureAwait(false);
            int id = MpegProgramSyntax.ReadId(Available.Span);
            if (id == 0xb9) { return 4; }
            if (id == 0xba)
            {
                await RequireHeaderAsync(12, token).ConfigureAwait(false);
                if ((Available.Span[4] & 0xc0) == 0x40)
                {
                    await RequireHeaderAsync(14, token).ConfigureAwait(false);
                    await RequireHeaderAsync(14 + (Available.Span[13] & 7), token).ConfigureAwait(false);
                }
                return MpegProgramSyntax.ReadPackLength(Available.Span);
            }
            await RequireHeaderAsync(6, token).ConfigureAwait(false);
            int length = BinaryPrimitives.ReadUInt16BigEndian(Available.Span[4..]);
            if (length == 0 && id is >= 0xe0 and <= 0xef)
            {
                await RequireHeaderAsync(7, token).ConfigureAwait(false);
                int start = 7;
                if ((Available.Span[6] & 0xc0) == 0x80)
                {
                    await RequireHeaderAsync(9, token).ConfigureAwait(false);
                    start = 9 + Available.Span[8];
                    await RequireHeaderAsync(start, token).ConfigureAwait(false);
                }
                return await FindEndAsync(start, 4, MpegProgramSyntax.FindPacketStart, token).ConfigureAwait(false);
            }
            if (length == 0 && id is 0xbd or >= 0xc0 and < 0xe0)
            {
                throw new InvalidDataException("Only video can use an unbounded MPEG PES length.");
            }
            await RequireHeaderAsync(6 + length, token).ConfigureAwait(false);
            return length + 6;
        }

        private async ValueTask RequireHeaderAsync(int size, CancellationToken token)
        {
            if (Available.Length < size && !await FillAsync(size, token).ConfigureAwait(false))
            {
                throw new InvalidDataException("The MPEG program stream ends inside a system packet.");
            }
        }
    }
}
