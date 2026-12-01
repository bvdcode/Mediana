// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Threading.Channels;

namespace Mediana.Execution
{
    internal static class MediaEncodeChannel
    {
        public static Channel<T> Create<T>(int capacity) => Channel.CreateBounded<T>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = true
        });

        public static async ValueTask<T?> ReadAsync<T>(ChannelReader<T> reader, CancellationToken token) where T : class
        {
            if (await reader.WaitToReadAsync(token).ConfigureAwait(false) && reader.TryRead(out T? value))
            {
                return value;
            }
            return null;
        }

        public static async ValueTask<Exception?> ObserveAsync(Task work, CancellationToken token)
        {
            await work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            return work.IsCanceled ? new OperationCanceledException(token) : work.Exception?.InnerException;
        }
    }
}
