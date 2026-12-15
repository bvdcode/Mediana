// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;

namespace Mediana
{
    public partial class ContainerSession
    {
        /// <summary>Visits sequential packets starting at the current cursor. Return false from the callback
        /// to stop after that packet. Use <see cref="MediaPacketView.Retain"/> for independent ownership.
        /// The session cannot be used concurrently or reentered. A read or callback failure faults it.</summary>
        /// <returns>True at end of input, false if the callback stopped the visit.</returns>
        public async ValueTask<bool> VisitPacketsAsync(Func<MediaPacketView, bool> visit,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(visit);
            Enter();
            bool succeeded = false;
            try
            {
                RequireActive();
                cancellationToken.ThrowIfCancellationRequested();
                CountPacketRead();
                packetsStarted = true;
                if (Options.MaxPacketReads.HasValue)
                {
                    visit = LimitReads(visit, cancellationToken);
                }
                bool ended = Reader is IBorrowedPacketReader borrowed
                    ? await borrowed.VisitPacketsAsync(visit, cancellationToken).ConfigureAwait(false)
                    : await VisitOwnedPacketsAsync(visit, cancellationToken).ConfigureAwait(false);
                succeeded = true;
                return ended;
            }
            finally
            {
                if (!succeeded) { faulted = true; }
                Volatile.Write(ref busy, 0);
            }
        }

        private Func<MediaPacketView, bool> LimitReads(Func<MediaPacketView, bool> visit, CancellationToken token) =>
            packet =>
            {
                if (!visit(packet)) { return false; }
                token.ThrowIfCancellationRequested();
                CountPacketRead();
                return true;
            };

        private async ValueTask<bool> VisitOwnedPacketsAsync(Func<MediaPacketView, bool> visit, CancellationToken token)
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                using MediaPacket? packet = await Reader.ReadPacketAsync(token).ConfigureAwait(false);
                if (packet is null) { return true; }
                if (!visit(new(packet))) { return false; }
            }
        }
    }
}
