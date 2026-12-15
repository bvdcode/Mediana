// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Fragments one borrowed VP9 access unit into single-spatial-layer RFC 9628 payloads.</summary>
    public ref struct RtpVp9Packetizer : IRtpVideoPacketizer
    {
        private const byte Start = 0x08;
        private const byte End = 0x04;
        private const byte Predicted = 0x40;
        private const byte HasPictureId = 0x80;

        private ReadOnlySpan<byte> remaining;
        private ReadOnlySpan<byte> following;
        private ReadOnlySpan<byte> index;
        private int nextFrame;
        private ulong subsequentFlags;
        private ushort encodedId;
        private byte flags;

        /// <summary>A superframe can carry hidden references followed by one displayed picture.
        /// Keep the input unchanged and use one 90 kHz timestamp until all payloads have been written.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public RtpVp9Packetizer(ReadOnlySpan<byte> accessUnit, ushort? pictureId = null)
        {
            if (pictureId > 0x7fff)
            {
                throw new ArgumentOutOfRangeException(nameof(pictureId));
            }
            if (pictureId is ushort id)
            {
                encodedId = (ushort)(id | 0x8000);
            }
            if (Vp9SuperframeIndex.HasIndexMarker(accessUnit))
            {
                StartSuperframe(accessUnit);
            }
            else
            {
                remaining = accessUnit;
                flags = FrameFlags(accessUnit, true);
            }
        }

        /// <summary>Current 15-bit picture ID, or the starting ID for the next access unit after the final payload.</summary>
        public readonly ushort? PictureId => encodedId == 0 ? null : (ushort)(encodedId & 0x7fff);

        /// <summary>Writes one RTP payload without transport headers. A marker ends one picture, including hidden pictures.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker)
        {
            if (remaining.IsEmpty)
            {
                written = 0;
                marker = false;
                return false;
            }
            int header = encodedId == 0 ? 1 : 3;
            if (destination.Length <= header)
            {
                throw new ArgumentException("The destination cannot hold a VP9 RTP fragment.", nameof(destination));
            }
            int count = Math.Min(remaining.Length, destination.Length - header);
            marker = count == remaining.Length;
            destination[0] = (byte)(flags | (marker ? End : 0));
            if (encodedId != 0)
            {
                BinaryPrimitives.WriteUInt16BigEndian(destination[1..], encodedId);
                if (marker)
                {
                    encodedId = (ushort)(((encodedId + 1) & 0x7fff) | 0x8000);
                }
            }
            remaining[..count].CopyTo(destination[header..]);
            written = header + count;
            remaining = remaining[count..];
            flags &= unchecked((byte)~Start);
            if (marker && !following.IsEmpty)
            {
                AdvanceSuperframe();
            }
            return true;
        }

        private void StartSuperframe(ReadOnlySpan<byte> data)
        {
            Span<Range> frames = stackalloc Range[Vp9SuperframeIndex.MaximumFrames];
            int count = Vp9SuperframeIndex.Read(data, data.Length, frames);
            remaining = data[frames[0]];
            flags = FrameFlags(remaining, count == 1);
            following = data[frames[0].End..frames[count - 1].End];
            index = data[frames[count - 1].End..];
            // Validate every member before emission. One descriptor octet per remaining picture fits in a ulong.
            for (int i = count - 1; i > 0; i--)
            {
                subsequentFlags = (subsequentFlags << 8) | FrameFlags(data[frames[i]], i == count - 1);
            }
            nextFrame = 1;
        }

        private void AdvanceSuperframe()
        {
            int length = Vp9SuperframeIndex.ReadMemberSize(index, nextFrame++);
            remaining = following[..length];
            following = following[length..];
            flags = (byte)(subsequentFlags & 0xff);
            subsequentFlags >>= 8;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private readonly byte FrameFlags(ReadOnlySpan<byte> frame, bool last)
        {
            Vp9FramePrefix prefix = Vp9FramePrefix.Read(frame, out bool key);
            if (!last && prefix.ShowFrame)
            {
                throw new ArgumentException("Only the last picture of a VP9 RTP access unit can be displayed.");
            }
            bool predicted = !key && (prefix.ShowFrame || !IsIntraOnly(frame, prefix.Profile));
            return (byte)(Start | (encodedId == 0 ? 0 : HasPictureId) | (predicted ? Predicted : 0));
        }

        private static bool IsIntraOnly(ReadOnlySpan<byte> hiddenFrame, int profile)
        {
            if (hiddenFrame.Length < 2)
            {
                throw new InvalidDataException("Truncated VP9 hidden frame header.");
            }
            int mask = profile == 3 ? 0x40 : 0x80;
            return (hiddenFrame[1] & mask) != 0;
        }
    }
}
