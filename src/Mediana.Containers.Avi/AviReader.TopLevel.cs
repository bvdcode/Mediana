// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.IO;

namespace Mediana.Containers.Avi
{
    public partial class AviReader
    {
        private async ValueTask<AviChunk?> ReadTopLevelChunkAsync(long offset, CancellationToken cancellationToken)
        {
            const int headerBytes = 8;
            long trailingBytes = sourceLength - offset;
            bool mayReadPadding = offset != 0 && options.ValidationMode.AllowsRecovery();
            if (trailingBytes >= headerBytes || !mayReadPadding)
            {
                AviChunk chunk = await ReadChunkAsync(offset, sourceLength, cancellationToken).ConfigureAwait(false);
                if (!mayReadPadding || chunk.Id != 0 || chunk.Length != 0)
                {
                    return chunk;
                }
                offset += headerBytes;
            }
            while (offset < sourceLength)
            {
                int count = (int)Math.Min(sourceLength - offset, scratch.Memory.Length);
                await source.ReadRequiredAtAsync(offset, scratch.Memory[..count], cancellationToken).ConfigureAwait(false);
                if (scratch.Span[..count].ContainsAnyExcept((byte)0))
                {
                    throw new InvalidDataException("Unexpected data follows the top-level AVI chunks.");
                }
                offset += count;
            }
            options.WarningHandler?.Invoke($"Ignored {trailingBytes} trailing zero bytes after the top-level AVI chunks.");
            return null;
        }
    }
}
