// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Containers;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Prepares independently indexed track copies/encoders for a whole input or selected presentation interval.
        /// Borrows reader and allocator. Uses the reader's declared timeline without implicit timestamp rebasing.
        /// Factories carry codec settings; compressed copies preserve encoded samples and do not apply container edits.
        /// Decoder storage respects the configured local input budget; preparation and encoding use the output allocator.</summary>
        public ValueTask<MediaProcessingSession> OpenProcessingAsync(IIndexedContainerReader reader,
            IReadOnlyList<MediaTrackRequest> tracks, MediaBufferAllocator allocator,
            MediaProcessingOptions? options = null, CancellationToken cancellationToken = default) =>
            OpenProcessingCoreAsync(reader, tracks, allocator, null, options, cancellationToken);

        internal async ValueTask<MediaProcessingSession> OpenProcessingCoreAsync(IIndexedContainerReader reader,
            IReadOnlyList<MediaTrackRequest> tracks, MediaBufferAllocator allocator, MediaBufferAllocator? inputAllocator,
            MediaProcessingOptions? options, CancellationToken cancellationToken, IndexedVideoContinuation? continuation = null)
        {
            ArgumentNullException.ThrowIfNull(reader);
            ArgumentNullException.ThrowIfNull(tracks);
            ArgumentNullException.ThrowIfNull(allocator);
            MediaTrackRequest[] selected = SelectProcessingTracks(tracks);
            options ??= new();
            options.Input.Validate();
            if (options.Selection is Core.Timing.MediaTimeRange range)
            { range.Start.TimeBase.Validate(); range.End.TimeBase.Validate(); }
            cancellationToken.ThrowIfCancellationRequested();
            MediaTrackResources resources = new();
            bool success = false;
            try
            {
                MediaTrackInput input = CreateProcessingInput(reader, allocator, inputAllocator, options, selected, resources, continuation);
                ProcessedMediaTrack[] sources = await OpenProcessedTracksAsync(selected, input, resources, cancellationToken)
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                MediaProcessingSession result = new(sources, resources);
                success = true;
                return result;
            }
            finally { if (!success) { await resources.DisposeAsync().ConfigureAwait(false); } }
        }

        private static MediaTrackRequest[] SelectProcessingTracks(IReadOnlyList<MediaTrackRequest> tracks)
        {
            MediaTrackRequest[] selected = tracks.ToArray();
            if (selected.Length == 0 || selected.Any(track => track is null) ||
                selected.Select(track => track.OutputStreamIndex).Distinct().Count() != selected.Length)
            {
                throw new ArgumentException("Select nonnull tracks with unique output stream indices.", nameof(tracks));
            }
            return selected;
        }

        private static MediaTrackInput CreateProcessingInput(IIndexedContainerReader reader, MediaBufferAllocator allocator,
            MediaBufferAllocator? inputAllocator, MediaProcessingOptions options, IReadOnlyList<MediaTrackRequest> selected,
            MediaTrackResources resources, IndexedVideoContinuation? continuation)
        {
            MediaReadBudget budget = continuation?.Budget ?? new(options.Input.MaxPacketReads, options.Input.MaxFrameReads);
            SemaphoreSlim? indexedReadGate = continuation?.ReadGate ?? (selected.Any(track => track is VideoEncodingRequest { BufferPreparedFrames: true })
                ? resources.Own(new SemaphoreSlim(1, 1)) : null);
            MediaTrackInput input = new(reader, allocator, inputAllocator ?? allocator.CreateScope(options.Input.BufferBudgetBytes),
                budget, resources, options.Selection, indexedReadGate, continuation);
            foreach (MediaTrackRequest track in selected)
            {
                _ = input.Select(track.InputStreamIndex);
            }
            return input;
        }

        private async ValueTask<ProcessedMediaTrack[]> OpenProcessedTracksAsync(IReadOnlyList<MediaTrackRequest> selected,
            MediaTrackInput input, MediaTrackResources resources, CancellationToken cancellationToken)
        {
            ProcessedMediaTrack[] sources = new ProcessedMediaTrack[selected.Count];
            for (int index = 0; index < selected.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sources[index] = resources.OwnAsync(await selected[index].OpenAsync(this, input, cancellationToken).ConfigureAwait(false));
            }
            return sources;
        }

        /// <summary>Reads one indexed container and muxes explicit copied or encoded audio/video tracks.
        /// Borrows source, destination and output allocator. No complete compressed or decoded file is retained.
        /// Sequential-only containers require a sequential processing operation.</summary>
        public async Task<MediaProcessingResult> ProcessAsync(IByteSource source, Stream destination,
            string containerFormatId, IReadOnlyList<MediaTrackRequest> tracks, MediaBufferAllocator allocator,
            MediaProcessingOptions? options = null, CancellationToken cancellationToken = default)
        {
            ValidateDestination(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new();
            await using ContainerSession container = await OpenContainerAsync(source, allocator, options.Input, cancellationToken).ConfigureAwait(false);
            return await container.UseIndexedReaderAsync(reader => WriteIndexedAsync(reader, destination, containerFormatId,
                tracks, allocator, container.Allocator, options, cancellationToken)).ConfigureAwait(false);
        }

        /// <summary>Processes selected tracks from an open indexed container, reusing its index across calls.
        /// Borrows the container, destination and output allocator. Forward complete-frame intervals can share a video decoder.
        /// Each output starts with a fresh encoder and writer. The container owns the retained decoder until a discontinuity or disposal.
        /// Calls on the same container must not overlap, including planning, packet reads and disposal.
        /// Input budgets in options apply to processing; opening the index uses the container's original options.</summary>
        public Task<MediaProcessingResult> ProcessIndexedAsync(ContainerSession container, Stream destination,
            string containerFormatId, IReadOnlyList<MediaTrackRequest> tracks, MediaBufferAllocator allocator,
            MediaProcessingOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(container);
            ValidateDestination(destination);
            ArgumentNullException.ThrowIfNull(allocator);
            options ??= new() { Input = container.Options };
            options.Input.Validate();
            ArgumentNullException.ThrowIfNull(tracks);
            MediaTrackRequest[] selected = tracks.ToArray();
            return container.UseIndexedReaderAsync(async reader =>
            {
                IndexedVideoContinuation? continuation = container.VideoIntervals.Begin(this, selected, container.Allocator, options);
                bool completed = false;
                try
                {
                    MediaProcessingResult result = await WriteIndexedAsync(reader, destination, containerFormatId, selected, allocator,
                        continuation?.Allocator ?? container.Allocator.CreateScope(options.Input.BufferBudgetBytes),
                        options, cancellationToken, continuation).ConfigureAwait(false);
                    completed = true;
                    return result;
                }
                finally
                {
                    container.VideoIntervals.Finish(completed);
                }
            });
        }

        private async Task<MediaProcessingResult> WriteIndexedAsync(IIndexedContainerReader reader, Stream destination,
            string containerFormatId, IReadOnlyList<MediaTrackRequest> tracks, MediaBufferAllocator allocator,
            MediaBufferAllocator inputAllocator, MediaProcessingOptions options, CancellationToken cancellationToken,
            IndexedVideoContinuation? continuation = null)
        {
            await using MediaProcessingSession session = await OpenProcessingCoreAsync(reader, tracks, allocator,
                inputAllocator, options, cancellationToken, continuation).ConfigureAwait(false);
            await using IContainerWriter writer = CreateContainerWriter(containerFormatId, destination, session.Streams, allocator);
            if (options.ApplyPresentationEdits)
            {
                ApplyPresentationEdits(writer, reader, tracks, options, cancellationToken);
            }
            return await session.WriteAsync(writer, cancellationToken).ConfigureAwait(false);
        }

        private static void ApplyPresentationEdits(IContainerWriter writer, IIndexedContainerReader reader,
            IReadOnlyList<MediaTrackRequest> tracks, MediaProcessingOptions options, CancellationToken cancellationToken)
        {
            IContainerPresentationWriter edits = writer as IContainerPresentationWriter
                ?? throw new NotSupportedException("The selected output cannot represent presentation edits.");
            if (options.Selection is MediaTimeRange selection)
            {
                edits.SetPresentationOrigin(selection.Start);
            }
            foreach (MediaTrackRequest request in tracks)
            {
                MediaTimeRange? range = options.Selection;
                if (request is PacketCopyRequest copy)
                {
                    range = copy.Selection ?? range;
                    if (reader is IContainerPresentationReader presentation &&
                        presentation.GetPresentationRange(request.InputStreamIndex, cancellationToken) is MediaTimeRange declared)
                    {
                        range = range.HasValue ? MediaTrackInput.Intersect(declared, range.Value) : declared;
                    }
                }
                if (range.HasValue)
                {
                    edits.SetPresentationRange(request.OutputStreamIndex, range.Value);
                }
            }
        }
    }
}
