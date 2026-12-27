// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs;
using Mediana.Containers;
using Mediana.Core.Memory;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Searches exposed picture/attachment capabilities in the explicitly supplied order.
        /// Uses registered image signatures, not names or declared media types. External references are not read.
        /// Null means no registered image was recognized among the inspected exposed entries, not proof of absence.
        /// Prefixes share the container allocator and are released before reading the selected owned payload.
        /// Borrows the single-consumer session; preserves packet/source cursors. Per-read session failure rules apply.
        /// Does not decode, retrieve external resources, select a video frame or retry after image decode failure.</summary>
        public async ValueTask<ContainerImage?> ReadContainerImageAsync(ContainerSession session, ContainerImageSearchOptions options,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(session);
            ArgumentNullException.ThrowIfNull(options);
            options.Validate();
            (ContainerImageCandidate Candidate, string DecoderId)? selected = await FindContainerImageCandidateAsync(
                session, options, cancellationToken).ConfigureAwait(false);
            if (selected is null)
            {
                return null;
            }
            return await ReadSelectedContainerImageAsync(session, selected.Value.Candidate, selected.Value.DecoderId,
                cancellationToken).ConfigureAwait(false);
        }

        private async ValueTask<(ContainerImageCandidate Candidate, string DecoderId)?> FindContainerImageCandidateAsync(
            ContainerSession session, ContainerImageSearchOptions options, CancellationToken cancellationToken)
        {
            int probeLength = GetImageProbeLength(options.Image, cancellationToken);
            session.ValidateActive();
            (ContainerImageCandidate Candidate, string DecoderId)? selected = null;
            WritableMediaBuffer? prefix = null;
            int visited = 0;
            try
            {
                foreach (ContainerImageCandidate candidate in ContainerImageCandidate.Enumerate(session, options.Sources))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (visited == options.MaxCandidates)
                    {
                        throw new NotSupportedException($"Container image search exceeds the configured limit of {options.MaxCandidates} declarations.");
                    }
                    visited++;
                    switch (candidate.DataKind)
                    {
                        case PictureDataKind.ExternalReference:
                            continue;
                        case PictureDataKind.Embedded:
                            break;
                        default:
                            throw new InvalidDataException("The container returned an unknown picture data kind.");
                    }
                    prefix ??= session.Allocator.Allocate(probeLength);
                    string? decoderId = await RecognizeContainerImageAsync(candidate, session, prefix,
                        options.Image, cancellationToken).ConfigureAwait(false);
                    if (decoderId is null)
                    {
                        continue;
                    }
                    selected = (candidate, decoderId);
                    break;
                }
            }
            finally
            {
                prefix?.Dispose();
            }
            cancellationToken.ThrowIfCancellationRequested();
            return selected;
        }

        private async ValueTask<string?> RecognizeContainerImageAsync(ContainerImageCandidate candidate,
            ContainerSession session, WritableMediaBuffer prefix, ImageOpenOptions options,
            CancellationToken cancellationToken)
        {
            int count = await candidate.ReadPrefixAsync(session, prefix.Memory, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            IImageDecoder? decoder = FindImageDecoder(prefix.Memory.Span[..count], candidate.ByteLength);
            if (decoder is null)
            {
                return null;
            }
            if (candidate.ByteLength > options.MaxInputBytes)
            {
                throw new NotSupportedException("The recognized container image exceeds the configured input byte limit.");
            }
            return decoder.ImplementationId;
        }

        private static async ValueTask<ContainerImage> ReadSelectedContainerImageAsync(ContainerSession session,
            ContainerImageCandidate image, string decoderId, CancellationToken cancellationToken)
        {
            MediaBuffer data = await image.ReadAsync(session, cancellationToken).ConfigureAwait(false);
            bool transferred = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (data.Memory.Length != image.ByteLength)
                {
                    throw new InvalidDataException("Container image bytes differ from their declared extent.");
                }
                ContainerImage result = new(image.Source, image.Index, decoderId, data);
                transferred = true;
                return result;
            }
            finally
            {
                if (!transferred)
                {
                    data.Dispose();
                }
            }
        }
    }
}
