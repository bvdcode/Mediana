// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    internal partial class MpegSystemsReader
    {
        private MpegProgramWindow? window;
        private IMpegSystemsCursor? cursor;
        private bool faulted;

        public static async ValueTask<IContainerReader> OpenProgressiveAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, string formatId, Func<MpegProgramWindow, IMpegSystemsCursor> create,
            ContainerStreamSelection? selection, CancellationToken token, int? discoveryBytes = null)
        {
            token.ThrowIfCancellationRequested();
            MpegProgramWindow window = new(source, allocator, retainPrevious: discoveryBytes is not null);
            bool transferred = false;
            try
            {
                IMpegSystemsCursor cursor = create(window);
                List<MpegSystemsPacket> packets = [];
                bool more;
                do
                {
                    if (selection is not null) { packets.Clear(); }
                    more = await cursor.ReadBatchAsync(packets, token).ConfigureAwait(false);
                }
                while (more && NeedsOpeningData(cursor, packets, selection, discoveryBytes));

                MpegSystemsTrack[] tracks = cursor.Tracks.OrderBy(track => track.Stream.StreamIndex).ToArray();
                if (tracks.Length == 0)
                {
                    throw new InvalidDataException("No recognized media streams were found in the MPEG opening.");
                }
                await ReadOpeningAsync(source, allocator, tracks, packets, token, window).ConfigureAwait(false);
                ContainerInfo info = new(formatId, streamInfo: tracks.Select(track => track.DescribeOpening()));
                MpegSystemsReader reader = new(source, allocator, tracks, packets, info)
                {
                    cursor = more ? cursor : null,
                    window = window
                };
                transferred = true;
                return reader;
            }
            finally
            {
                if (!transferred) { window.Dispose(); }
            }
        }

        private static bool NeedsOpeningData(IMpegSystemsCursor cursor, List<MpegSystemsPacket> packets,
            ContainerStreamSelection? selection, int? discoveryBytes)
        {
            if (packets.Count == 0) { return true; }
            if (selection is not null)
            {
                MpegSystemsTrack? selected = cursor.Tracks.FirstOrDefault(track => track.Stream.Kind == selection.Kind &&
                    (selection.StreamIndex is null || selection.StreamIndex == track.Stream.StreamIndex));
                if (selected is null && discoveryBytes.HasValue) { return false; }
                return selected is null || !packets.Exists(packet => packet.StreamIndex == selected.Stream.StreamIndex);
            }
            return cursor.Position < discoveryBytes &&
                cursor.Tracks.Any(track => !packets.Exists(packet => packet.StreamIndex == track.Stream.StreamIndex));
        }

        private async ValueTask<bool> RefillAsync(CancellationToken token)
        {
            if (cursor is null) { return false; }
            packets.Clear();
            position = 0;
            faulted = true;
            while (cursor is not null && packets.Count == 0)
            {
                if (!await cursor.ReadBatchAsync(packets, token).ConfigureAwait(false))
                {
                    cursor = null;
                }
                packets.RemoveAll(packet => packet.StreamIndex >= tracks.Length);
            }
            faulted = false;
            return packets.Count != 0;
        }

        private static ValueTask CopyRangeAsync(IRandomAccessByteSource source, MpegProgramWindow? window,
            long offset, Memory<byte> destination, CancellationToken token) =>
            window is null ? source.ReadExactlyAtAsync(offset, destination, token) : window.CopyAsync(offset, destination, token);
    }
}
