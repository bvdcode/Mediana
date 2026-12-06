// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;
using Mediana.IO;

namespace Mediana.Containers.MpegTs
{
    /// <summary>Reads H.264 Annex B elementary video as forward-only fragments without container timestamps.</summary>
    public class H264ElementaryReaderFactory : IContainerReaderFactory
    {
        private static ReadOnlySpan<byte> StartCode => [0, 0, 1];

        public string ImplementationId => "h264.managed";
        public int ProbeLength => 409;

        public bool CanRead(ReadOnlySpan<byte> prefix) => !FindSequence(prefix).IsEmpty;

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
                if (count == 0)
                {
                    break;
                }
                read += count;
            }
            ReadOnlySpan<byte> sequence = FindSequence(header.Span[..read]);
            if (sequence.IsEmpty)
            {
                throw new InvalidDataException("The H.264 elementary stream requires an opening Annex B sequence parameter set.");
            }
            EncodedStreamInfo stream = new(0, MediaKind.Video, "h264", StreamFormats.AvcAnnexB, new(1, 1),
                sequence, VideoDisplayMatrix.Identity);
            using MediaBuffer ownedHeader = header.Publish();
            using MediaBuffer opening = ownedHeader.Slice(0, read);
            return new ElementaryVideoReader(source, allocator, stream, new("h264"), opening);
        }

        private static ReadOnlySpan<byte> FindSequence(ReadOnlySpan<byte> data)
        {
            int start = data.IndexOf(StartCode);
            if (start < 0 || data[..start].IndexOfAnyExcept((byte)0) >= 0)
            {
                return [];
            }
            ReadOnlySpan<byte> units = data[(start + StartCode.Length)..];
            while (!units.IsEmpty)
            {
                int next = units.IndexOf(StartCode);
                if (next < 0 || (units[0] & 0x80) != 0)
                {
                    return [];
                }
                int type = units[0] & 31;
                if (type == 7)
                {
                    ReadOnlySpan<byte> sequence = units[..next].TrimEnd((byte)0);
                    return sequence.Length >= 4 && (sequence[0] & 0x60) != 0 &&
                        H264SequenceParser.IsSupportedProfile(sequence[1]) ? sequence : [];
                }
                if (type is not (6 or 8 or 9 or 12 or 13 or 14 or 15))
                {
                    return [];
                }
                units = units[(next + StartCode.Length)..];
            }
            return [];
        }
    }
}
