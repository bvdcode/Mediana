// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaBlockAdditionsReader : IDisposable
    {
        private const uint AdditionsId = 0x75A1;
        private const uint MoreId = 0xA6;
        private const uint AdditionalId = 0xA5;
        private const uint AddId = 0xEE;
        private const ulong WebmVp9ItuT35Id = 4;
        private static ReadOnlySpan<uint> Fields => [AdditionalId, AddId];

        private readonly IRandomAccessByteSource source;
        private readonly MediaBufferAllocator allocator;
        private readonly int maximumFrameBytes;
        private readonly MatroskaElementBudget budget;
        private readonly MatroskaMetadataReader metadata;

        public MatroskaBlockAdditionsReader(IRandomAccessByteSource source, MediaBufferAllocator allocator,
            int maximumFrameBytes, MatroskaMetadataLimits limits, int maximumSizeWidth)
        {
            this.source = source;
            this.allocator = allocator;
            this.maximumFrameBytes = maximumFrameBytes;
            budget = new(limits.MaximumElements);
            metadata = new(source, allocator, limits, maximumSizeWidth, budget);
        }

        public async ValueTask<bool> ReadAsync(EbmlElement additions, ulong maximumId, bool hasAlpha,
            bool allowImplicitItuT35, List<MediaPacketSideData> sideData, CancellationToken token)
        {
            budget.Reset();
            metadata.ValidateMaster(additions, AdditionsId);
            HashSet<ulong> ids = [];
            bool recoveredItuT35 = false;
            long offset = additions.DataOffset;
            while (await metadata.ReadChildAsync(additions, offset, token).ConfigureAwait(false) is EbmlElement child)
            {
                offset = child.EndOffset!.Value;
                if (child.Id != MoreId)
                {
                    continue;
                }
                (ulong id, EbmlElement payload) = await ReadMoreAsync(child, token).ConfigureAwait(false);
                bool implicitItuT35 = id == WebmVp9ItuT35Id && id > maximumId && allowImplicitItuT35;
                if (id == 0 || (id > maximumId && !implicitItuT35) || !ids.Add(id))
                {
                    throw new InvalidDataException("Matroska BlockAddID must be positive, unique within the block and within the track maximum.");
                }
                recoveredItuT35 |= implicitItuT35;
                if (payload.DataSize > maximumFrameBytes)
                {
                    throw new NotSupportedException("Matroska BlockAdditional exceeds the configured frame byte limit.");
                }
                string kind = MatroskaBlockAdditional.GetKind(id);
                int length = (int)payload.DataSize!.Value;
                using WritableMediaBuffer writable = allocator.Allocate(Math.Max(1, length));
                await source.ReadRequiredAtAsync(payload.DataOffset, writable.Memory[..length], token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                using MediaBuffer buffer = writable.Publish();
                using MediaBuffer data = buffer.Slice(0, length);
                bool isAlpha = hasAlpha && id == 1;
                sideData.EnsureCapacity(sideData.Count + (isAlpha ? 2 : 1));
                sideData.Add(new(kind, data));
                if (isAlpha)
                {
                    sideData.Add(new(EncodedAlphaPlane.Kind, data));
                }
            }
            if (ids.Count == 0)
            {
                throw new InvalidDataException("Matroska BlockAdditions requires at least one BlockMore.");
            }
            return recoveredItuT35;
        }

        private async ValueTask<(ulong Id, EbmlElement Payload)> ReadMoreAsync(EbmlElement more, CancellationToken token)
        {
            MatroskaFieldSet seen = new();
            ulong id = 1;
            EbmlElement? data = null;
            long offset = more.DataOffset;
            while (await metadata.ReadChildAsync(more, offset, token).ConfigureAwait(false) is EbmlElement child)
            {
                offset = child.EndOffset!.Value;
                if (!seen.TryMark(child.Id, Fields))
                {
                    continue;
                }
                switch (child.Id)
                {
                    case AddId:
                        id = await metadata.ReadUnsignedAsync(child, 1, token).ConfigureAwait(false);
                        break;
                    case AdditionalId:
                        data = child;
                        break;
                }
            }
            return (id, data ?? throw new InvalidDataException("Matroska BlockMore requires BlockAdditional."));
        }

        public void Dispose() => metadata.Dispose();
    }
}
