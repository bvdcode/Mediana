// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaBlockOutput : IDisposable
    {
        private const uint ClusterId = 0x1F43B675;
        private const uint ClusterTimestampId = 0xE7;
        private const uint SimpleBlockId = 0xA3;
        private const uint BlockGroupId = 0xA0;
        private const uint BlockId = 0xA1;
        private const uint BlockAdditionsId = 0x75A1;
        private const uint BlockMoreId = 0xA6;
        private const uint BlockAdditionalId = 0xA5;
        private const uint BlockDurationId = 0x9B;
        private const uint ReferenceBlockId = 0xFB;
        private const uint DiscardPaddingId = 0x75A2;
        private readonly Stream destination;
        private readonly bool indexed;
        private readonly bool hasVideo;
        private readonly MediaBufferBuilder scratch;
        private readonly MediaBufferBuilder cues;
        private readonly EbmlOutput ebml;
        private readonly EbmlOutput cueOutput;
        private readonly MatroskaMuxHeader header = new();
        private readonly byte[] patch = new byte[sizeof(ulong)];
        private long clusterTimestamp = -1;
        private long clusterSizeOffset;
        private long clusterPosition;
        private long lastTimestamp = -1;
        private long endNanoseconds;

        internal MatroskaBlockOutput(Stream destination, bool hasVideo, MediaBufferAllocator allocator)
        {
            this.destination = destination;
            this.hasVideo = hasVideo;
            indexed = destination.CanSeek;
            scratch = new(allocator);
            cues = new(allocator);
            ebml = new(scratch);
            cueOutput = new(cues);
        }

        internal async ValueTask StartAsync(IEnumerable<MatroskaMuxTrack> tracks, bool webm, ulong scale, CancellationToken token)
        {
            header.Write(ebml, indexed ? destination.Position : 0, tracks, webm, indexed, scale);
            await destination.WriteAsync(scratch.Memory, token).ConfigureAwait(false);
        }

        internal async ValueTask WriteAsync(MatroskaMuxFrame frame, bool video, ReadOnlyMemory<byte> payload,
            ReadOnlyMemory<byte> alpha, CancellationToken token)
        {
            if (frame.Timestamp < lastTimestamp)
            {
                throw new InvalidDataException("Supply interleaved Matroska packets in timestamp order.");
            }
            bool key = video && frame.KeyFrame;
            bool begin = clusterTimestamp < 0 || frame.Timestamp - clusterTimestamp > short.MaxValue ||
                key && frame.Timestamp != clusterTimestamp;
            scratch.Clear();
            if (begin)
            {
                if (indexed)
                {
                    if (clusterTimestamp >= 0) { await CloseClusterAsync(token).ConfigureAwait(false); }
                    clusterPosition = destination.Position - header.SegmentStart;
                }
                clusterTimestamp = frame.Timestamp;
                int size = ebml.BeginOpenMaster(ClusterId);
                if (indexed) { clusterSizeOffset = checked(destination.Position + size); }
                ebml.WriteUnsigned(ClusterTimestampId, (ulong)clusterTimestamp);
            }
            if (indexed && (key || !hasVideo && begin))
            {
                long relative = destination.Position + ebml.Position - clusterSizeOffset - EbmlOutput.MasterSizeWidth;
                WriteCue(frame, relative);
            }
            ulong moreBytes = 0;
            ulong additionsBytes = 0;
            ulong extraBytes = 0;
            if (!alpha.IsEmpty)
            {
                moreBytes = ElementBytes(BlockAdditionalId, (uint)alpha.Length);
                additionsBytes = ElementBytes(BlockMoreId, moreBytes);
                extraBytes = ElementBytes(BlockAdditionsId, additionsBytes);
            }
            WriteBlockPrefix(frame, payload.Length, extraBytes);
            await destination.WriteAsync(scratch.Memory, token).ConfigureAwait(false);
            await destination.WriteAsync(payload, token).ConfigureAwait(false);
            if (!alpha.IsEmpty)
            {
                scratch.Clear();
                ebml.WriteElementHeader(BlockAdditionsId, additionsBytes);
                ebml.WriteElementHeader(BlockMoreId, moreBytes);
                ebml.WriteElementHeader(BlockAdditionalId, (uint)alpha.Length);
                await destination.WriteAsync(scratch.Memory, token).ConfigureAwait(false);
                await destination.WriteAsync(alpha, token).ConfigureAwait(false);
            }
            lastTimestamp = frame.Timestamp;
            endNanoseconds = Math.Max(endNanoseconds, frame.EndNanoseconds);
        }

        private static ulong ElementBytes(uint id, ulong dataSize) =>
            dataSize + (uint)EbmlOutput.ElementHeaderWidth(id, dataSize);

        private void WriteBlockPrefix(MatroskaMuxFrame frame, int packetBytes, ulong extraBytes)
        {
            int trackBytes = EbmlOutput.SizeWidth((uint)frame.Track);
            ulong blockBytes = (ulong)packetBytes + (uint)trackBytes + 3;
            bool group = frame.Duration != 0 || frame.DiscardPadding != 0 || extraBytes != 0;
            if (group)
            {
                ulong length = ElementBytes(BlockId, blockBytes) + extraBytes;
                if (frame.Duration != 0) { length += (uint)EbmlOutput.UnsignedElementWidth(BlockDurationId, (ulong)frame.Duration); }
                if (!frame.KeyFrame) { length += (uint)EbmlOutput.UnsignedElementWidth(ReferenceBlockId, 0); }
                if (frame.DiscardPadding != 0)
                {
                    length += sizeof(long) + (uint)EbmlOutput.ElementHeaderWidth(DiscardPaddingId, sizeof(long));
                }
                ebml.WriteElementHeader(BlockGroupId, length);
                if (frame.Duration != 0) { ebml.WriteUnsigned(BlockDurationId, (ulong)frame.Duration); }
                if (!frame.KeyFrame) { ebml.WriteUnsigned(ReferenceBlockId, 0); }
                if (frame.DiscardPadding != 0) { ebml.PatchWord(ebml.ReserveWord(DiscardPaddingId), (ulong)frame.DiscardPadding); }
            }
            ebml.WriteElementHeader(group ? BlockId : SimpleBlockId, blockBytes);
            Span<byte> prefix = scratch.Append(trackBytes + 3, 0);
            EbmlOutput.WriteSize(prefix[..trackBytes], (uint)frame.Track);
            BinaryPrimitives.WriteInt16BigEndian(prefix[trackBytes..], checked((short)(frame.Timestamp - clusterTimestamp)));
            prefix[^1] = (byte)((!group && frame.KeyFrame ? 0x80 : 0) | (frame.Invisible ? 0x08 : 0));
        }

        private void WriteCue(MatroskaMuxFrame frame, long relative)
        {
            int point = cueOutput.BeginMaster(0xBB);
            cueOutput.WriteUnsigned(0xB3, (ulong)frame.Timestamp);
            int positions = cueOutput.BeginMaster(0xB7);
            cueOutput.WriteUnsigned(0xF7, (ulong)frame.Track);
            cueOutput.WriteUnsigned(0xF1, (ulong)clusterPosition);
            cueOutput.WriteUnsigned(0xF0, (ulong)relative);
            cueOutput.EndMaster(positions);
            cueOutput.EndMaster(point);
        }

        internal async ValueTask CompleteAsync(ulong scale, bool knownEnd, CancellationToken token)
        {
            if (!indexed) { return; }
            await CloseClusterAsync(token).ConfigureAwait(false);
            ulong cuesPosition = (ulong)(destination.Position - header.SegmentStart);
            scratch.Clear();
            ebml.WriteElementHeader(MatroskaMuxHeader.CuesId, (uint)cues.Length);
            await destination.WriteAsync(scratch.Memory, token).ConfigureAwait(false);
            await destination.WriteAsync(cues.Memory, token).ConfigureAwait(false);
            long end = destination.Position;
            await PatchWordAsync(header.CuesPositionOffset, cuesPosition, token).ConfigureAwait(false);
            if (knownEnd && endNanoseconds > 0)
            {
                double duration = (double)endNanoseconds / scale;
                await PatchWordAsync(header.DurationOffset, BitConverter.DoubleToUInt64Bits(duration), token).ConfigureAwait(false);
            }
            else
            {
                destination.Position = header.DurationOffset - 3;
                await destination.WriteAsync(new byte[] { 0xEC, 0x40, sizeof(double) }, token).ConfigureAwait(false);
            }
            destination.Position = header.SegmentSizeOffset;
            EbmlOutput.WriteSize(patch, (ulong)(end - header.SegmentStart));
            await destination.WriteAsync(patch, token).ConfigureAwait(false);
            destination.Position = end;
        }

        private async ValueTask CloseClusterAsync(CancellationToken token)
        {
            long end = destination.Position;
            destination.Position = clusterSizeOffset;
            EbmlOutput.WriteSize(patch, (ulong)(end - clusterSizeOffset - EbmlOutput.MasterSizeWidth));
            await destination.WriteAsync(patch, token).ConfigureAwait(false);
            destination.Position = end;
        }

        private async ValueTask PatchWordAsync(long position, ulong value, CancellationToken token)
        {
            destination.Position = position;
            BinaryPrimitives.WriteUInt64BigEndian(patch, value);
            await destination.WriteAsync(patch, token).ConfigureAwait(false);
        }

        public void Dispose()
        {
            scratch.Dispose();
            cues.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
