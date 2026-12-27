// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Containers.Id3;
using Mediana.Core.Memory;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Opens encoded packets using registered container probes, without creating a decoder.
        /// Borrows the source. Sequential probing is replayed; random access preserves the caller's cursor.</summary>
        public ValueTask<ContainerSession> OpenContainerAsync(IByteSource source,
            MediaOpenOptions? options = null, CancellationToken cancellationToken = default)
        {
            options ??= new MediaOpenOptions();
            options.Validate();
            return OpenContainerCoreAsync(source, new(options.BufferBudgetBytes), options, cancellationToken);
        }

        /// <summary>Opens a container using a scope of the caller's allocator for probing, index and packet storage.
        /// Borrows source and allocator; the input budget also counts against the caller's shared budget.</summary>
        public ValueTask<ContainerSession> OpenContainerAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            return OpenContainerCoreAsync(source, allocator.CreateScope(options.BufferBudgetBytes), options, cancellationToken);
        }

        private ValueTask<ContainerSession> OpenContainerForStreamAsync(IByteSource source, MediaBufferAllocator? allocator,
            MediaOpenOptions? options, ContainerStreamSelection selection, CancellationToken cancellationToken)
        {
            options ??= new();
            options.Validate();
            MediaBufferAllocator scope = allocator?.CreateScope(options.BufferBudgetBytes) ?? new(options.BufferBudgetBytes);
            return OpenContainerCoreAsync(source, scope, options, cancellationToken, selection);
        }

        private async ValueTask<ContainerSession> OpenContainerCoreAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions options, CancellationToken cancellationToken, ContainerStreamSelection? selection = null)
        {
            ArgumentNullException.ThrowIfNull(source);
            cancellationToken.ThrowIfCancellationRequested();
            if (containers.Length == 0)
            {
                throw new NotSupportedException("No container readers are registered.");
            }
            (int probeLength, int preferred) = GetContainerProbePlan(source, options);
            if (probeLength > options.MaxProbeBytes)
            {
                throw new NotSupportedException("Registered container probing exceeds the configured probe limit.");
            }
            return await OpenProbedContainerAsync(source, allocator, options, cancellationToken, selection, probeLength, preferred).ConfigureAwait(false);
        }

        private (int ProbeLength, int PreferredSequentialRead) GetContainerProbePlan(IByteSource source, MediaOpenOptions options)
        {
            int probeLength = 0;
            int preferred = source is IRandomAccessByteSource
                ? 0
                : Math.Min(options.MaxProbeBytes, SequentialInputWindow.DefaultWindowBytes);
            foreach (IContainerReaderFactory factory in containers)
            {
                probeLength = Math.Max(probeLength, factory.ProbeLength);
                if (preferred > probeLength)
                {
                    preferred = factory.SupportsLeadingId3v2 ? 0 : Math.Min(preferred, factory.PreferredSequentialReadSize);
                }
            }
            return (probeLength, preferred);
        }

        private async ValueTask<ContainerSession> OpenProbedContainerAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions options, CancellationToken cancellationToken, ContainerStreamSelection? selection,
            int probeLength, int preferred)
        {
            (MediaBuffer signature, int read, IByteSource replay, bool leadingId3) =
                await OpenProbeInputAsync(source, allocator, probeLength, options.MaxProbeBytes, cancellationToken, preferred).ConfigureAwait(false);
            using MediaBuffer prefix = signature;
            IContainerReader? reader = null;
            bool transferred = false;
            try
            {
                IContainerReaderFactory factory = FindContainer(prefix.Memory.Span[..read], leadingId3)
                    ?? throw new NotSupportedException("No registered container reader recognizes the input.");
                reader = await OpenReaderAsync(factory, replay, allocator, selection, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                ContainerSession session = new(reader, replay, allocator, options, selection is null ? factory : null);
                transferred = true;
                return session;
            }
            finally
            {
                if (!transferred)
                {
                    await DisposeFailedOpenAsync(reader, replay).ConfigureAwait(false);
                }
            }
        }

        private static ValueTask<IContainerReader> OpenReaderAsync(IContainerReaderFactory factory, IByteSource replay,
            MediaBufferAllocator allocator, ContainerStreamSelection? selection, CancellationToken cancellationToken) =>
            selection is ContainerStreamSelection selected
                ? factory.OpenSelectedAsync(replay, allocator, selected, cancellationToken)
                : factory.OpenAsync(replay, allocator, cancellationToken);

        private static async ValueTask DisposeFailedOpenAsync(IContainerReader? reader, IByteSource replay)
        {
            try
            {
                if (reader is not null)
                {
                    await reader.DisposeAsync().ConfigureAwait(false);
                }
            }
            finally
            {
                await replay.DisposeAsync().ConfigureAwait(false);
            }
        }

        private async ValueTask<(MediaBuffer Signature, int Read, IByteSource Replay, bool LeadingId3)> OpenProbeInputAsync(
            IByteSource source, MediaBufferAllocator allocator, int probeLength, int maxProbeBytes,
            CancellationToken cancellationToken, int preferred = 0)
        {
            using WritableMediaBuffer writable = SequentialInputWindow.AllocateProbe(allocator, probeLength, preferred);
            int read = await MediaInputProbe.ReadPrefixAsync(source, writable.Memory, probeLength, cancellationToken).ConfigureAwait(false);
            bool tagged = Id3TagHeader.HasSignature(writable.Memory.Span[..read]) &&
                containers.Any(factory => factory.SupportsLeadingId3v2);
            IByteSource? extendedReplay = null;
            if (tagged)
            {
                (read, extendedReplay) = await MediaInputProbe.ReadAfterId3Async(source, writable.Memory, read, maxProbeBytes,
                    allocator, cancellationToken).ConfigureAwait(false);
            }
            using MediaBuffer prefix = writable.Publish();
            IByteSource replay = extendedReplay ?? MediaInputProbe.Replay(source, prefix, read);
            return (prefix.Retain(), Math.Min(probeLength, read), replay, tagged);
        }

        internal async ValueTask<IContainerCueIndex?> OpenCuesAsync(IRandomAccessByteSource source,
            MediaBufferAllocator allocator, int? videoStreamIndex, CancellationToken token)
        {
            int length = containers.Max(factory => factory.ProbeLength);
            using WritableMediaBuffer prefix = allocator.Allocate(length);
            int read = await MediaInputProbe.ReadPrefixAsync(source, prefix.Memory, length, token).ConfigureAwait(false);
            if (FindContainer(prefix.Memory.Span[..read], false) is not IContainerCueIndexFactory factory)
            {
                return null;
            }
            return await factory.OpenCueIndexAsync(source, allocator, videoStreamIndex, token).ConfigureAwait(false);
        }

        private IContainerReaderFactory? FindContainer(ReadOnlySpan<byte> prefix, bool leadingId3)
        {
            IContainerReaderFactory? selected = null;
            foreach (IContainerReaderFactory factory in containers)
            {
                if ((!leadingId3 || factory.SupportsLeadingId3v2) && factory.CanRead(prefix))
                {
                    if (selected is not null)
                    {
                        throw new NotSupportedException("Multiple container readers match; register a single implementation for this input.");
                    }
                    selected = factory;
                }
            }
            return selected;
        }

    }
}
