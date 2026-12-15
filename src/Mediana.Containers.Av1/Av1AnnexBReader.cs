// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Av1
{
    internal class Av1AnnexBReader(IByteSource source, MediaBufferAllocator allocator, bool allowRecovery, Action<string>? warningHandler)
        : Av1ElementaryReader(source, allocator, "av1-annexb")
    {
        private MediaBuffer? splitUnit;
        private int splitOffset;

        protected override async ValueTask<MediaBuffer?> ReadUnitAsync(CancellationToken cancellationToken)
        {
            if (splitUnit is MediaBuffer remaining)
            {
                int bytes = Av1AnnexBFraming.FindNextPacket(remaining.Memory.Span[splitOffset..], cancellationToken);
                MediaBuffer packet = remaining.Slice(splitOffset, bytes);
                splitOffset += bytes;
                if (splitOffset == remaining.Memory.Length) { ReleasePendingUnits(); }
                return packet;
            }
            int? length = await ReadLengthAsync(cancellationToken).ConfigureAwait(false);
            if (length is null) { return null; }
            if (length.Value == 0 || length.Value > Array.MaxLength)
            {
                throw new InvalidDataException("The AV1 Annex B temporal unit length is invalid.");
            }
            using WritableMediaBuffer unit = Allocator.Allocate(length.Value);
            await CopyAsync(unit.Memory, cancellationToken).ConfigureAwait(false);
            int normalizedBytes = Av1AnnexBFraming.Normalize(unit.Span, allowRecovery, cancellationToken, out int firstPacketBytes);
            using MediaBuffer complete = unit.Publish();
            if (firstPacketBytes == 0) { return complete.Slice(0, normalizedBytes); }
            warningHandler?.Invoke("Split an AV1 Annex B temporal unit at an additional delimiter followed by a sequence header.");
            splitUnit = complete.Slice(firstPacketBytes, normalizedBytes - firstPacketBytes);
            splitOffset = 0;
            return complete.Slice(0, firstPacketBytes);
        }

        protected override void ReleasePendingUnits()
        {
            MediaBuffer? pending = splitUnit;
            splitUnit = null;
            pending?.Dispose();
        }

        private async ValueTask<int?> ReadLengthAsync(CancellationToken cancellationToken)
        {
            do
            {
                ReadOnlySpan<byte> prefix = Prefix;
                int buffered = prefix.Length;
                if (Av1ObuSize.TryReadLength(ref prefix, out int length))
                {
                    Advance(buffered - prefix.Length);
                    return length;
                }
                if (buffered >= Av1ObuSize.MaximumBytes)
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
