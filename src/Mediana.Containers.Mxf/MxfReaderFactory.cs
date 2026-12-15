// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.IO;

namespace Mediana.Containers.Mxf
{
    /// <summary>Opens indexed MXF OP1a and OP-Atom files with generic container essence.</summary>
    public class MxfReaderFactory : IContainerReaderFactory
    {
        private readonly MxfReadOptions options;

        public MxfReaderFactory() : this(new())
        {
        }

        public MxfReaderFactory(MxfReadOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            this.options = options;
        }

        public string ImplementationId => "mxf.managed";
        public int ProbeLength => 16;
        public bool CanRead(ReadOnlySpan<byte> prefix) => MxfDirectory.IsHeader(prefix);

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            if (source is not IRandomAccessByteSource { Length: long length } random)
            {
                throw new NotSupportedException("MXF requires a known-length random access source.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            using MxfDirectory directory = new(random, allocator);
            await directory.ScanAsync(length, cancellationToken).ConfigureAwait(false);
            List<MxfTrack> tracks = [];
            List<EncodedStreamInfo> streams = [];
            List<ContainerStreamInfo> descriptions = [];
            bool opened = false;
            try
            {
                MediaDuration? declared = null;
                MediaDuration? indexed = null;
                foreach (MxfTrackSource item in directory.ResolveTracks())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    MxfTrack track = new(tracks.Count, item.Essence, allocator);
                    tracks.Add(track);
                    streams.Add(await track.BuildAsync(random, item, directory.IsAtom, options, cancellationToken).ConfigureAwait(false));
                    descriptions.Add(track.Describe(item.Declared));
                    declared = Longest(declared, item.Declared);
                    indexed = Longest(indexed, track.Duration);
                }
                if (tracks.Count == 0)
                {
                    throw new NotSupportedException("MXF contains no local picture or sound tracks.");
                }
                ContainerInfo info = new("mxf", declared, directory.Metadata, descriptions, null, null, indexed);
                MxfReader reader = new(random, allocator, tracks.ToArray(), streams.AsReadOnly(), info);
                opened = true;
                return reader;
            }
            finally
            {
                if (!opened)
                {
                    foreach (MxfTrack track in tracks) { track.Dispose(); }
                }
            }
        }

        private static MediaDuration? Longest(MediaDuration? current, MediaDuration? next)
        {
            if (current is not { } left) { return next; }
            if (next is not { } right) { return current; }
            return new MediaTimestamp(left.Value, left.TimeBase).CompareTo(new(right.Value, right.TimeBase)) >= 0 ? left : right;
        }
    }
}
