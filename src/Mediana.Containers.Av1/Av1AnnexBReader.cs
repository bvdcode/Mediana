// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Av1
{
    internal class Av1AnnexBReader(IByteSource source, MediaBufferAllocator allocator)
        : Av1ElementaryReader(source, allocator, "av1-annexb")
    {
        protected override async ValueTask<MediaBuffer?> ReadUnitAsync(CancellationToken cancellationToken)
        {
            int? length = await ReadLengthAsync(cancellationToken).ConfigureAwait(false);
            if (length is null) { return null; }
            if (length.Value == 0 || length.Value > Array.MaxLength)
            {
                throw new InvalidDataException("The AV1 Annex B temporal unit length is invalid.");
            }
            using WritableMediaBuffer unit = Allocator.Allocate(length.Value);
            await CopyAsync(unit.Memory, cancellationToken).ConfigureAwait(false);
            int normalizedBytes = Av1AnnexBFraming.Normalize(unit.Span, cancellationToken);
            using MediaBuffer complete = unit.Publish();
            return complete.Slice(0, normalizedBytes);
        }

        private async ValueTask<int?> ReadLengthAsync(CancellationToken cancellationToken)
        {
            do
            {
                ReadOnlySpan<byte> prefix = Prefix;
                int buffered = prefix.Length;
                if (Av1ObuFraming.TryReadLength(ref prefix, out int length))
                {
                    Advance(buffered - prefix.Length);
                    return length;
                }
                if (buffered >= Av1ObuFraming.MaximumLengthBytes)
                {
                    throw new InvalidDataException("The AV1 Annex B temporal unit length is invalid.");
                }
            }
            while (await RefillAsync(cancellationToken).ConfigureAwait(false));

            if (!Prefix.IsEmpty)
            {
                throw new InvalidDataException("The AV1 Annex B temporal unit length is truncated.");
            }
            return null;
        }
    }
}
