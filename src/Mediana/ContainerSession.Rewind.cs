// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.IO;

namespace Mediana
{
    public partial class ContainerSession
    {
        /// <summary>True when the session can restart its sequential reader at the original source offset.</summary>
        public bool CanRewind => rewindFactory is not null && replay is RandomAccessCursorByteSource;

        /// <summary>Reopens the original reader on the same input and budget. Previously returned packets
        /// remain valid. Indexed readers may rebuild the index. Use indexed reads for random access.</summary>
        public async ValueTask RewindAsync(CancellationToken cancellationToken = default)
        {
            Enter();
            try
            {
                RequireActive();
                if (rewindFactory is null || replay is not RandomAccessCursorByteSource cursor)
                {
                    throw new NotSupportedException("The container cannot restart from the source origin.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                faulted = true;
                VideoIntervals.Clear();
                IContainerReader previous = Reader;
                reader = null;
                await previous.DisposeAsync().ConfigureAwait(false);
                cursor.Rewind();
                reader = await rewindFactory.OpenAsync(cursor, Allocator, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                faulted = false;
            }
            finally { Volatile.Write(ref busy, 0); }
        }
    }
}
