// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaSequentialInput(IByteSource source, MediaBufferAllocator allocator)
        : SequentialInputWindow(source, allocator)
    {
        private const int HeaderBytes = 4 + 8;
        public int MaximumSizeWidth { get; set; } = 8;

        /// <summary>Borrowed until the next cursor advance or refill.</summary>
        public ReadOnlyMemory<byte> GetPayload(EbmlElement element) =>
            GetRange(element.DataOffset, element.EndOffset!.Value);

        public ReadOnlyMemory<byte> GetRange(long offset, long end) =>
            Available.Slice(checked((int)(offset - Position)), checked((int)(end - offset)));

        public EbmlElement? ReadChild(long offset, long end) => offset == end ? null :
            EbmlElement.ReadHeader(Available.Span[checked((int)(offset - Position))..], offset, end, maximumSizeWidth: MaximumSizeWidth);

        public bool TryPeekHeader(long? boundary, out EbmlElement element)
        {
            if (Available.Length >= HeaderBytes)
            {
                element = EbmlElement.ReadHeader(Available.Span, Position, boundary, maximumSizeWidth: MaximumSizeWidth);
                return true;
            }
            element = default;
            return false;
        }

        public async ValueTask<EbmlElement?> PeekHeaderAsync(long? boundary, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (Position == boundary)
            {
                return null;
            }
            if (TryPeekHeader(boundary, out EbmlElement element))
            {
                return element;
            }
            if (Available.IsEmpty && !await FillAsync(1, token).ConfigureAwait(false))
            {
                if (boundary is not null)
                {
                    throw new EndOfStreamException("The input ends inside a Matroska element.");
                }
                return null;
            }
            int idWidth = EbmlInteger.GetWidth(Available.Span[0]);
            if (idWidth > 4 || idWidth >= boundary - Position)
            {
                throw new InvalidDataException("The EBML element ID is invalid or exceeds its parent.");
            }
            await RequireAsync(idWidth + 1, token).ConfigureAwait(false);
            int sizeWidth = EbmlInteger.GetWidth(Available.Span[idWidth]);
            if (sizeWidth > MaximumSizeWidth || idWidth + sizeWidth > boundary - Position)
            {
                throw new InvalidDataException("The EBML element size is invalid or exceeds its parent.");
            }
            await RequireAsync(idWidth + sizeWidth, token).ConfigureAwait(false);
            return EbmlElement.ReadHeader(Available.Span, Position, boundary, maximumSizeWidth: MaximumSizeWidth);
        }
    }
}
