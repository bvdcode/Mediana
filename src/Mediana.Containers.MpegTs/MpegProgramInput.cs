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
        public const int UnboundedVideo = 0;

        public ValueTask<int> ReadUnitAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return TryReadUnit(Available.Span, out int size)
                ? ValueTask.FromResult(size)
                : ReadRemainingAsync(size, token);
        }

        public static bool TryReadUnit(ReadOnlySpan<byte> data, out int size)
        {
            size = 4;
            if (data.Length < size) { return false; }
            int id = MpegProgramSyntax.ReadId(data);
            if (id == 0xb9) { return true; }
            if (id == 0xba) { return MpegProgramSyntax.TryReadPackLength(data, out size); }

            size = 6;
            if (data.Length < size) { return false; }
            int length = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
            if (length == 0 && id is 0xbd or >= 0xc0 and <= 0xef)
            {
                if (id < 0xe0) { throw new InvalidDataException("Only video can use an unbounded MPEG PES length."); }
                size = UnboundedVideo;
                return false;
            }
            size += length;
            return size <= data.Length;
        }

        private async ValueTask<int> ReadRemainingAsync(int required, CancellationToken token)
        {
            while (required != UnboundedVideo)
            {
                if (!await FillAsync(required, token).ConfigureAwait(false))
                {
                    EnsureEndOfStream();
                    return 0;
                }
                if (TryReadUnit(Available.Span, out required)) { return required; }
            }

            return await ReadUnboundedAsync(token).ConfigureAwait(false);
        }

        public void EnsureEndOfStream()
        {
            if (!Available.IsEmpty || Length is long length && length != Position)
            {
                throw new InvalidDataException("The MPEG program stream ends inside a system packet.");
            }
        }

        public async ValueTask<int> ReadUnboundedAsync(CancellationToken token)
        {
            int required;
            while (!TryReadUnboundedStart(Available.Span, out required))
            {
                await RequireHeaderAsync(required, token).ConfigureAwait(false);
            }
            return await FindEndAsync(required, 4, MpegProgramSyntax.FindPacketStart, token).ConfigureAwait(false);
        }

        public static bool TryReadUnboundedStart(ReadOnlySpan<byte> data, out int required)
        {
            required = 7;
            if (data.Length < required) { return false; }
            if ((data[6] & 0xc0) != 0x80) { return true; }
            required = 9;
            if (data.Length < required) { return false; }
            required += data[8];
            return data.Length >= required;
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
