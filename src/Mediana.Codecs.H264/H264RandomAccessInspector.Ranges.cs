// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;

namespace Mediana.Codecs.H264
{
    public partial class H264RandomAccessInspector
    {
        private const int SliceHeaderLookahead = 256;
        private const int InlinePacketBytes = 1024;
        private const int HeaderWorkspaceBytes = 16 * 1024;

        public async ValueTask<RandomAccessInspection> InspectAsync(int packetSize,
            Func<int, Memory<byte>, CancellationToken, ValueTask> readExactly,
            MediaBufferAllocator allocator, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(packetSize);
            ArgumentNullException.ThrowIfNull(readExactly);
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            int lengthSize = configuration.LengthSize;
            if (!hasCompleteAccessUnits || packetSize == 0)
            {
                return RandomAccessInspection.Inconclusive;
            }

            using WritableMediaBuffer workspace = allocator.Allocate(Math.Min(HeaderWorkspaceBytes, packetSize));
            if (lengthSize == 0)
            {
                return await InspectAnnexBAsync(packetSize, readExactly, workspace, allocator, cancellationToken).ConfigureAwait(false);
            }
            int position = 0;
            int written = 0;
            int available = 0;
            int nals = 0;
            bool seenIdr = false;
            int lookahead = packetSize <= InlinePacketBytes ? packetSize : lengthSize + SliceHeaderLookahead;
            while (position < packetSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(packetSize - position, Math.Min(lookahead, workspace.Memory.Length - written));
                if (count <= lengthSize || nals++ == options.MaxNalsPerPacket)
                {
                    return RandomAccessInspection.Inconclusive;
                }
                if (available < count)
                {
                    await readExactly(position + available, workspace.Memory.Slice(written + available, count - available),
                        cancellationToken).ConfigureAwait(false);
                }
                uint length = H264NalReader.ReadLength(workspace.Span[written..], lengthSize);
                if (length == 0 || length > packetSize - position - lengthSize)
                {
                    return RandomAccessInspection.Inconclusive;
                }
                int nalSize = (int)length;
                byte header = workspace.Span[written + lengthSize];
                if ((header & 0x80) != 0)
                {
                    return RandomAccessInspection.Inconclusive;
                }
                int type = header & 31;
                if (type == 1)
                {
                    return seenIdr ? RandomAccessInspection.Inconclusive : RandomAccessInspection.NotIndependent;
                }
                int kept = type is 5 or 19 && packetSize > InlinePacketBytes ? Math.Min(nalSize, count - lengthSize) : nalSize;
                if (kept > workspace.Memory.Length - written - lengthSize)
                {
                    return RandomAccessInspection.Inconclusive;
                }
                int extent = kept + lengthSize;
                if (extent > count)
                {
                    await readExactly(position + count, workspace.Memory.Slice(written + count, extent - count),
                        cancellationToken).ConfigureAwait(false);
                }
                if (kept != nalSize)
                {
                    WriteLength(workspace.Span[written..], lengthSize, kept);
                }
                seenIdr |= type == 5;
                available = kept == nalSize ? Math.Max(0, count - extent) : 0;
                written += extent;
                position += lengthSize + nalSize;
            }
            cancellationToken.ThrowIfCancellationRequested();
            return InspectHeaders(workspace.Memory[..written], cancellationToken);
        }

        private RandomAccessInspection InspectHeaders(ReadOnlyMemory<byte> headers, CancellationToken cancellationToken)
        {
            try
            {
                H264Configuration opening = requiresInBandParameterSets
                    ? H264Configuration.EmptyAnnexB.WithLengthSize(configuration.LengthSize) : configuration;
                H264AccessUnit unit = H264AccessUnitReader.Read(headers, opening, options, cancellationToken);
                if (unit.Slices.Count == 0 || H264Nal.Type(unit.Slices[0].Span) != 5)
                {
                    return RandomAccessInspection.NotIndependent;
                }
                if (H264Support.GetUnsupportedReason(unit.Configuration, options.ValidationMode) is not null)
                {
                    return RandomAccessInspection.Inconclusive;
                }
                IReadOnlyList<H264SliceRegion> slices = H264SliceHeaders.Read(unit, options, cancellationToken);
                H264SliceHeader first = slices[0].Header;
                ValidateAuxiliaryHeader(unit, first, cancellationToken);
                if (first.Structure != H264PictureStructure.Frame ||
                    (requirePriorOutput && (first.NoOutputOfPriorPictures || !first.Sequence.FrameMbsOnly)))
                {
                    return RandomAccessInspection.Inconclusive;
                }
                return RandomAccessInspection.Independent;
            }
            catch (Exception failure) when (failure is InvalidDataException or NotSupportedException)
            {
                // A partial slice header or syntax outside the supported subset cannot certify the boundary.
                return RandomAccessInspection.Inconclusive;
            }
        }

        private static void WriteLength(Span<byte> destination, int lengthSize, int length)
        {
            switch (lengthSize)
            {
                case 1:
                    destination[0] = checked((byte)length);
                    break;
                case 2:
                    BinaryPrimitives.WriteUInt16BigEndian(destination, checked((ushort)length));
                    break;
                case 4:
                    BinaryPrimitives.WriteInt32BigEndian(destination, length);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(lengthSize));
            }
        }
    }
}
