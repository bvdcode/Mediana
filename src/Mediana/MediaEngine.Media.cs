// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Containers;
using Mediana.Execution;
using Mediana.IO;

namespace Mediana
{
    public partial class MediaEngine
    {
        /// <summary>Opens one demuxer and independent decoders for all audio/video streams or an explicit selection.
        /// Sequential sources are supported when the registered container reader supports them.
        /// Output preserves each stream's order; consumers coordinate presentation clocks themselves.</summary>
        public async ValueTask<MediaSession> OpenMediaAsync(IByteSource source, IReadOnlyCollection<int>? streamIndices = null,
            MediaOpenOptions? options = null, CancellationToken cancellationToken = default)
        {
            int[]? selected = ValidateStreamIndices(streamIndices);
            options ??= new();
            ContainerSession container = await OpenContainerAsync(source, options, cancellationToken).ConfigureAwait(false);
            List<MediaDecodeTrack> tracks = [];
            try
            {
                EncodedStreamInfo[] streams = SelectMediaStreams(container, selected, nameof(streamIndices));
                if (streams.Length == 0)
                {
                    throw new NotSupportedException("The input contains no selected audio or video streams.");
                }
                CreateMediaDecodeTracks(streams, container, tracks, cancellationToken);
                MediaDecodeGroup group = new(container, tracks, options.MaxFrameReads, container.Reader as IIndexedPresentationTimingReader);
                cancellationToken.ThrowIfCancellationRequested();
                MediaSession session = new(container, group, streams);
                return session;
            }
            catch (Exception error)
            {
                await MediaResourceCleanup.DisposeAllAsync(tracks, container, error).ConfigureAwait(false);
                throw;
            }
        }

        private static EncodedStreamInfo[] SelectMediaStreams(ContainerSession container, int[]? selected,
            string parameterName)
        {
            return selected is null
                ? container.Streams.Where(stream => stream.Kind is MediaKind.Audio or MediaKind.Video).ToArray()
                : selected.Select(index => container.Streams.SingleOrDefault(stream => stream.StreamIndex == index)
                    ?? throw new ArgumentException("The selected stream does not exist.", parameterName)).ToArray();
        }

        private void CreateMediaDecodeTracks(IReadOnlyList<EncodedStreamInfo> streams, ContainerSession container,
            List<MediaDecodeTrack> tracks, CancellationToken cancellationToken)
        {
            foreach (EncodedStreamInfo stream in streams)
            {
                cancellationToken.ThrowIfCancellationRequested();
                tracks.Add(CreateMediaDecodeTrack(stream, container));
            }
        }

        private static int[]? ValidateStreamIndices(IReadOnlyCollection<int>? streamIndices)
        {
            if (streamIndices is null)
            {
                return null;
            }
            int[] selected = streamIndices.ToArray();
            if (selected.Length == 0 || selected.Distinct().Count() != selected.Length || selected.Any(index => index < 0))
            {
                throw new ArgumentException("Select unique nonnegative stream indices.", nameof(streamIndices));
            }
            return selected;
        }

        private MediaDecodeTrack CreateMediaDecodeTrack(EncodedStreamInfo stream, ContainerSession container) => stream.Kind switch
        {
            MediaKind.Audio => MediaDecodeTrack.Audio(stream, SelectDecoder(stream, audioDecoders).Create(stream, container.Allocator)),
            MediaKind.Video => MediaDecodeTrack.Video(stream, SelectDecoder(stream, decoders).Create(stream, container.Allocator)),
            _ => throw new NotSupportedException("The selected stream is not audio or video.")
        };
    }
}
