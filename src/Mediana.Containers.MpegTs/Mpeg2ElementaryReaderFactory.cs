// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads forward-only H.262 elementary video as untimed byte fragments.</summary>
    public class Mpeg2ElementaryReaderFactory : IContainerReaderFactory
    {
        public string ImplementationId => "mpeg2video.managed";
        public int ProbeLength => 256;

        public bool CanRead(ReadOnlySpan<byte> prefix) => MpegVideoSequence.HasElementarySequence(prefix);

        public async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            using WritableMediaBuffer header = allocator.Allocate(ProbeLength);
            int read = 0;
            while (read < ProbeLength && !CanRead(header.Span[..read]))
            {
                int count = await source.ReadAsync(header.Memory[read..], cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if ((uint)count > (uint)(ProbeLength - read))
                {
                    throw new InvalidDataException("The source returned an invalid read length.");
                }
                if (count == 0) { break; }
                read += count;
            }
            ReadOnlySpan<byte> prefix = header.Span[..read];
            if (!CanRead(prefix) || MpegVideoSequence.Read(prefix) is not { Mpeg2: true } sequence)
            {
                throw new InvalidDataException("The MPEG-2 elementary stream requires an opening sequence header and extension.");
            }
            using MediaBuffer ownedHeader = header.Publish();
            using MediaBuffer opening = ownedHeader.Slice(0, read);
            TimeBase clock = new(checked((int)sequence.Rate.Denominator), checked((int)sequence.Rate.Numerator));
            EncodedStreamInfo stream = new(0, MediaKind.Video, "mpeg2video", StreamFormats.Mpeg2Video, clock,
                displayMatrix: VideoDisplayMatrix.Identity)
            { PresentationOrigin = new(0, clock) };
            ContainerInfo info = new("mpeg2video", streamInfo: [new(0, null, null, null, null, null, null, sequence.Rate)]);
            return new ElementaryVideoReader(source, allocator, stream, info, opening, sequence.Metadata);
        }
    }
}
