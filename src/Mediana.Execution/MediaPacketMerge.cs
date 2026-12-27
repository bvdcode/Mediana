// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Timing;

namespace Mediana.Execution
{
    /// <summary>Merges known decode times with at most one owned pending packet per source.
    /// Borrows sources and writer. Source order breaks equal-time ties. Each stream must have strictly increasing DTS.
    /// Success finalizes the writer; failure releases pending packets without finalizing it.</summary>
    public static class MediaPacketMerge
    {
        public static Task<long> WriteAsync(IReadOnlyList<IEncodedPacketSource> sources, IContainerWriter writer,
            CancellationToken cancellationToken = default) => WriteAsync(sources, writer, null, cancellationToken);

        /// <summary>Invokes the observer after each successful packet write. The packet is borrowed only
        /// for the callback; retain it explicitly to extend its lifetime. Cancellation aborts without completing the writer.</summary>
        public static Task<long> WriteAsync(IReadOnlyList<IEncodedPacketSource> sources, IContainerWriter writer,
            Action<MediaPacket>? packetWritten, CancellationToken cancellationToken) =>
            WriteAsync(sources, writer, packetWritten, null, cancellationToken);

        internal static async Task<long> WriteAsync(IReadOnlyList<IEncodedPacketSource> sources, IContainerWriter writer,
            Action<MediaPacket>? packetWritten, Action? beforeCompletion, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(sources);
            ArgumentNullException.ThrowIfNull(writer);
            IEncodedPacketSource[] inputs = sources.ToArray();
            if (inputs.Length == 0 || inputs.Any(source => source is null))
            {
                throw new ArgumentException("Select nonempty sources with unique stream indices.", nameof(sources));
            }
            int[] streamIndices = inputs.Select(source => source.Stream.StreamIndex).ToArray();
            if (streamIndices.Distinct().Count() != inputs.Length)
            {
                throw new ArgumentException("Select nonempty sources with unique stream indices.", nameof(sources));
            }
            MediaPacketMergeCursor[] cursors = inputs.Select(source => new MediaPacketMergeCursor(source)).ToArray();
            long written = 0;
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    for (int index = 0; index < cursors.Length; index++)
                    {
                        await cursors[index].ReadIfNeededAsync(cancellationToken).ConfigureAwait(false);
                    }
                    int selected = FindNextCursor(cursors);
                    if (selected < 0)
                    {
                        beforeCompletion?.Invoke();
                        await writer.CompleteAsync(cancellationToken).ConfigureAwait(false);
                        return written;
                    }
                    using MediaPacket output = cursors[selected].TakePending();
                    await writer.WritePacketAsync(output, cancellationToken).ConfigureAwait(false);
                    written = checked(written + 1);
                    packetWritten?.Invoke(output);
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
            finally
            {
                foreach (MediaPacketMergeCursor cursor in cursors)
                {
                    cursor.Dispose();
                }
            }
        }

        private static int FindNextCursor(IReadOnlyList<MediaPacketMergeCursor> cursors)
        {
            int selected = -1;
            for (int index = 0; index < cursors.Count; index++)
            {
                MediaPacket? next = cursors[index].Pending;
                if (next is not null && (selected < 0 ||
                    next.DecodeTime!.Value.CompareTo(cursors[selected].Pending!.DecodeTime!.Value) < 0))
                {
                    selected = index;
                }
            }
            return selected;
        }
    }
}
