// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Av1
{
    internal class Av1ObuStreamReader(IByteSource source, MediaBufferAllocator allocator)
        : Av1ElementaryReader(source, allocator, "av1-obu")
    {
        private const int InitialUnitCapacity = 2048;

        protected override async ValueTask<MediaBuffer?> ReadUnitAsync(CancellationToken cancellationToken)
        {
            WritableMediaBuffer? unit = null;
            int written = 0;
            try
            {
                while (await ReadHeaderAsync(cancellationToken).ConfigureAwait(false) is (int type, int bytes))
                {
                    if (type == 2 && written != 0) { break; }
                    if (written == 0 && type != 2)
                    {
                        throw new InvalidDataException("An AV1 low-overhead temporal unit must start with a temporal delimiter.");
                    }
                    if (bytes > Array.MaxLength - written)
                    {
                        throw new InvalidDataException("The AV1 low-overhead temporal unit exceeds the buffer size range.");
                    }
                    if (unit is null || written + bytes > unit.Memory.Length)
                    {
                        unit = Grow(unit, written, written + bytes);
                    }
                    await CopyAsync(unit.Memory.Slice(written, bytes), cancellationToken).ConfigureAwait(false);
                    written += bytes;
                }
                if (unit is null) { return null; }
                using MediaBuffer complete = unit.Publish();
                return complete.Slice(0, written);
            }
            finally { unit?.Dispose(); }
        }

        private async ValueTask<(int Type, int Bytes)?> ReadHeaderAsync(CancellationToken cancellationToken)
        {
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Av1ObuFraming.TryReadSizedHeader(Prefix, out int type, out int bytes)) { return (type, bytes); }
                if (Prefix.Length >= Av1ObuFraming.MaximumHeaderBytes)
                {
                    throw new InvalidDataException("The AV1 low-overhead OBU header is invalid.");
                }
            }
            while (await RefillAsync(cancellationToken).ConfigureAwait(false));

            if (!Prefix.IsEmpty)
            {
                throw new InvalidDataException("The AV1 low-overhead OBU header is truncated or invalid.");
            }
            return null;
        }

        private WritableMediaBuffer Grow(WritableMediaBuffer? unit, int written, int required)
        {
            int previousCapacity = unit?.Memory.Length ?? 0;
            int doubled = (int)Math.Min((long)previousCapacity * 2, Array.MaxLength);
            WritableMediaBuffer expanded = Allocator.Allocate(Math.Max(required, Math.Max(doubled, InitialUnitCapacity)));
            if (unit is null) { return expanded; }
            bool transferred = false;
            try
            {
                unit.Span[..written].CopyTo(expanded.Span);
                unit.Dispose();
                transferred = true;
                return expanded;
            }
            finally
            {
                if (!transferred) { expanded.Dispose(); }
            }
        }
    }
}
