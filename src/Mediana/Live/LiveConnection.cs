// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Execution;

namespace Mediana
{
    internal class LiveConnection(LiveReaderFactory open, MediaBufferAllocator allocator, LiveReconnectOptions policy,
        TimeProvider clock, Func<IContainerReader, CancellationToken, LivePlaybackRun> create)
    {
        public async Task ReceiveAsync(LivePlaybackSession session, MediaReadBudget budget, CancellationToken token)
        {
            long retries = 0;
            TimeSpan delay = policy.InitialDelay;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                long before = session.Decoded;
                LivePlaybackRun? run = null;
                IContainerReader? reader = null;
                Exception failure;
                try
                {
                    reader = await OpenAsync(token).ConfigureAwait(false);
                    ArgumentNullException.ThrowIfNull(reader);
                    try { run = create(reader, token); }
                    catch (Exception setupError)
                    {
                        await MediaResourceCleanup.DisposeAllAsync([], reader, setupError).ConfigureAwait(false);
                        throw;
                    }
                    await session.PlayAsync(run, budget, token).ConfigureAwait(false);
                    if (!policy.ReconnectOnEnd) { return; }
                    failure = new EndOfStreamException("The live source ended.");
                }
                catch (Exception error) when (!token.IsCancellationRequested && error is not OperationCanceledException &&
                    (reader is null || ReferenceEquals(run?.ReadFailure, error)))
                {
                    failure = error;
                }

                token.ThrowIfCancellationRequested();
                if (session.Decoded != before)
                {
                    retries = 0;
                    delay = policy.InitialDelay;
                }
                if ((policy.MaxRetries is int limit && retries >= limit) || !policy.CanRetry(failure))
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
                }
                session.Disconnect(failure);
                await Task.Delay(delay, clock, token).ConfigureAwait(false);
                delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, policy.MaxDelay.Ticks));
                retries++;
            }
        }

        private async ValueTask<IContainerReader> OpenAsync(CancellationToken token)
        {
            if (policy.ConnectTimeout is not TimeSpan duration) { return await open(allocator, token).ConfigureAwait(false); }
            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(duration);
            try { return await open(allocator, deadline.Token).ConfigureAwait(false); }
            catch (OperationCanceledException error) when (!token.IsCancellationRequested && deadline.IsCancellationRequested)
            {
                throw new TimeoutException("Timed out opening the live media source.", error);
            }
        }
    }
}
