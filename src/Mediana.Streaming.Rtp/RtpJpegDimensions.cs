// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;

namespace Mediana.Streaming.Rtp
{
    internal static class RtpJpegDimensions
    {
        public static (int Width, int Height) Resolve(RtpJpegFrameHeader frame, (int Width, int Height)? extension,
            int? declaredWidth, int? declaredHeight)
        {
            int width = extension?.Width ?? declaredWidth ?? 0;
            int height = extension?.Height ?? declaredHeight ?? 0;
            if (MatchesBlocks(frame.Width, width) && MatchesBlocks(frame.Height, height))
            {
                return (width, height);
            }
            return (frame.Width == 0 ? width : frame.Width, frame.Height == 0 ? height : frame.Height);
        }

        private static bool MatchesBlocks(int padded, int exact) =>
            exact > 0 && (padded == 0 || padded - exact is >= 0 and < 8);

        public static (int Width, int Height)? Read(RtpPacket packet)
        {
            if (packet.HeaderExtensionProfile is not (0xffd8 or 0xffff))
            {
                return null;
            }
            ReadOnlySpan<byte> data = packet.HeaderExtension.Span;
            while (data.Length >= 4 && data[0] == 255)
            {
                byte marker = data[1];
                if (marker == 255)
                {
                    data = data[1..];
                    continue;
                }
                if (marker == 216)
                {
                    data = data[2..];
                    continue;
                }
                int length = BinaryPrimitives.ReadUInt16BigEndian(data[2..]);
                if (length < 2 || length > data.Length - 2)
                {
                    return null;
                }
                if (marker is 192 or 193 && length >= 8)
                {
                    return (BinaryPrimitives.ReadUInt16BigEndian(data[7..]), BinaryPrimitives.ReadUInt16BigEndian(data[5..]));
                }
                data = data[(length + 2)..];
            }
            return null;
        }
    }
}
