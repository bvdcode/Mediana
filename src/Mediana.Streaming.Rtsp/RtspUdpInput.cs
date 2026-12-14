// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Net;
using System.Net.Sockets;
using Mediana.Core.Memory;

namespace Mediana.Streaming.Rtsp
{
    internal class RtspUdpInput(Socket socket, RtspTrack track, bool control, MediaBufferAllocator allocator) : IDisposable
    {
        private readonly WritableMediaBuffer storage = allocator.Allocate(ushort.MaxValue);
        private Task<int>? pending;

        public RtspTrack Track { get; } = track;
        public bool IsControl { get; } = control;

        public Task<int> ReceiveAsync(CancellationToken cancellationToken) =>
            pending ??= socket.ReceiveAsync(storage.Memory, SocketFlags.None, cancellationToken).AsTask();

        public ReadOnlyMemory<byte> Take(int count)
        {
            pending = null;
            return storage.Memory[..count];
        }

        public async ValueTask WaitForReceiveAsync()
        {
            if (pending is not null)
            {
                await ((Task)pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }


        public void Dispose()
        {
            storage.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
