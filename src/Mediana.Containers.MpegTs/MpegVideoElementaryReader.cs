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
    internal static class MpegVideoElementaryReader
    {
        public static async ValueTask<IContainerReader> OpenAsync(IByteSource source, MediaBufferAllocator allocator,
            int probeLength, Func<ReadOnlySpan<byte>, bool> recognizes, bool mpeg2, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            using WritableMediaBuffer header = allocator.Allocate(probeLength);
            int read = await ElementaryVideoReader.ReadOpeningAsync(source, header.Memory, recognizes, cancellationToken).ConfigureAwait(false);
            ReadOnlySpan<byte> prefix = header.Span[..read];
            if (!recognizes(prefix) || MpegVideoSequence.Read(prefix) is not MpegVideoSequence sequence || sequence.Mpeg2 != mpeg2)
            {
                throw new InvalidDataException(mpeg2
                    ? "The MPEG-2 elementary stream requires an opening sequence header and extension."
                    : "The MPEG-1 elementary stream requires an opening sequence header.");
            }
            using MediaBuffer ownedHeader = header.Publish();
            using MediaBuffer opening = ownedHeader.Slice(0, read);
            TimeBase clock = new(checked((int)sequence.Rate.Denominator), checked((int)sequence.Rate.Numerator));
            string codec = mpeg2 ? "mpeg2video" : "mpeg1video";
            EncodedStreamFormat format = mpeg2 ? StreamFormats.Mpeg2Video : StreamFormats.Mpeg1Video;
            EncodedStreamInfo stream = new(0, MediaKind.Video, codec, format, clock, displayMatrix: VideoDisplayMatrix.Identity)
            {
                PresentationOrigin = new(0, clock)
            };
            ContainerInfo info = new(codec, streamInfo: [new(0, null, null, null, null, null, null, sequence.Rate)]);
            return new ElementaryVideoReader(source, allocator, stream, info, opening, sequence.Metadata);
        }
    }
}
