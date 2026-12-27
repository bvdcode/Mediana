// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core.Memory;
using Mediana.Core.Metadata;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Inspects recognized media without decoding pictures, audio samples or document pages.
        /// Readers may index the complete input and inspect codec headers or configured payload checksums.
        /// Borrows the source; random access preserves its cursor.
        /// Metadata is independent of source lifetime. Sequential input is consumed on failure.</summary>
        public ValueTask<MediaInfo> ProbeAsync(IByteSource source, MediaOpenOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            options ??= new MediaOpenOptions();
            options.Validate();
            return ProbeCoreAsync(source, new(options.BufferBudgetBytes), options, cancellationToken);
        }

        internal async ValueTask<MediaInfo> ProbeCoreAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (imageDecoders.Length == 0 && imageInspectors.Length == 0)
            {
                return await ProbeContainerAsync(source, allocator, options, cancellationToken).ConfigureAwait(false);
            }
            return await ProbeRecognizedInputAsync(source, allocator, options, cancellationToken).ConfigureAwait(false);
        }

        private async ValueTask<MediaInfo> ProbeContainerAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions options, CancellationToken cancellationToken)
        {
            await using ContainerSession session = await OpenContainerCoreAsync(source, allocator, options, cancellationToken).ConfigureAwait(false);
            return await ReadContainerInfoAsync(session.Reader, session.Allocator, options.MaxProbeBytes, cancellationToken).ConfigureAwait(false);
        }

        private async ValueTask<MediaInfo> ProbeRecognizedInputAsync(IByteSource source, MediaBufferAllocator allocator,
            MediaOpenOptions options, CancellationToken cancellationToken)
        {
            int probeLength = Math.Max(ImageInspectionProbeLength, containers.Select(factory => factory.ProbeLength).DefaultIfEmpty().Max());
            if (probeLength > options.MaxProbeBytes)
            {
                throw new NotSupportedException("Registered media recognition exceeds the configured probe byte limit.");
            }
            (MediaBuffer signature, int read, IByteSource inputSource, bool leadingId3) =
                await OpenProbeInputAsync(source, allocator, probeLength, options.MaxProbeBytes, cancellationToken).ConfigureAwait(false);
            using MediaBuffer prefix = signature;
            await using IByteSource replay = inputSource;
            IImageInfoReader? reader = leadingId3 ? null : FindImageInfoReader(prefix.Memory.Span[..read],
                source.Length ?? (read < prefix.Memory.Length ? read : null));
            IContainerReaderFactory? factory = reader is null ? FindContainer(prefix.Memory.Span[..read], leadingId3) : null;
            if (factory is not null)
            {
                await using IContainerReader container = await factory.OpenAsync(replay, allocator, cancellationToken).ConfigureAwait(false);
                return await ReadContainerInfoAsync(container, allocator, options.MaxProbeBytes, cancellationToken).ConfigureAwait(false);
            }
            if (leadingId3)
            {
                throw new NotSupportedException("No registered container reader recognizes the input after the ID3 tag.");
            }
            return await ProbeImageAsync(replay, reader, allocator, options, cancellationToken).ConfigureAwait(false);
        }

        private async ValueTask<MediaInfo> ProbeImageAsync(IByteSource replay, IImageInfoReader? reader,
            MediaBufferAllocator allocator, MediaOpenOptions options, CancellationToken cancellationToken)
        {
            using MediaBuffer input = await EncodedImageInput.ReadAsync(replay, options.MaxImageInputBytes, allocator, cancellationToken).ConfigureAwait(false);
            reader ??= FindImageInfoReader(input.Memory.Span[..Math.Min(ImageInspectionProbeLength, input.Memory.Length)], input.Memory.Length)
                ?? throw new NotSupportedException("No registered media metadata reader recognizes the input.");
            ImageInfo image = await reader.ReadInfoAsync(input.Memory, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(image);
            return new MediaInfo(image);
        }
    }
}
