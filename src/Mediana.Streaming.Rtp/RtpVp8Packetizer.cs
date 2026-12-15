// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    /// <summary>Fragments a borrowed VP8 frame into RFC 7741 payloads without partition splitting metadata.</summary>
    public ref struct RtpVp8Packetizer : IRtpVideoPacketizer
    {
        private ReadOnlySpan<byte> remaining;
        private readonly ushort? pictureId;
        private readonly bool nonReference;
        private bool first;

        /// <summary>Use the same 90 kHz timestamp for all payloads of this frame.</summary>
        public RtpVp8Packetizer(ReadOnlySpan<byte> frame, ushort? pictureId = null, bool nonReference = false)
        {
            if (pictureId > 0x7fff)
            {
                throw new ArgumentOutOfRangeException(nameof(pictureId));
            }
            Vp8FrameTag.Read(frame, frame.Length);
            remaining = frame;
            this.pictureId = pictureId;
            this.nonReference = nonReference;
            first = true;
        }

        /// <summary>Writes one payload excluding the RTP header. Returns false once the frame is exhausted.</summary>
        public bool TryWritePayload(scoped Span<byte> destination, out int written, out bool marker)
        {
            written = 0;
            marker = false;
            if (remaining.IsEmpty)
            {
                return false;
            }
            int header = pictureId switch
            {
                null => 1,
                <= 127 => 3,
                _ => 4
            };
            int count = Math.Min(remaining.Length, destination.Length - header);
            if (count < (first ? Vp8FrameTag.HeaderBytes : 1))
            {
                throw new ArgumentException("The destination cannot hold a VP8 RTP payload.", nameof(destination));
            }
            destination[0] = (byte)((first ? 0x10 : 0) | (nonReference ? 0x20 : 0));
            if (pictureId is ushort id)
            {
                destination[0] |= 0x80;
                destination[1] = 0x80;
                if (header == 4)
                {
                    destination[2] = (byte)(0x80 | (id >> 8));
                }
                destination[header - 1] = (byte)(id & 0xff);
            }
            remaining[..count].CopyTo(destination[header..]);
            remaining = remaining[count..];
            written = header + count;
            marker = remaining.IsEmpty;
            first = false;
            return true;
        }
    }
}
