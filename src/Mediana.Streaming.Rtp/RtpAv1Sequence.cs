// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal static class RtpAv1Sequence
    {
        internal static bool StartsWithKeyFrame(Av1ObuReader reader)
        {
            bool reduced = false;
            bool sequence = false;
            while (reader.TryRead(out int type, out ReadOnlySpan<byte> body))
            {
                if (type == 1 && !body.IsEmpty)
                {
                    sequence = true;
                    reduced = (body[0] & 8) != 0;
                }
                if (type is 3 or 6)
                {
                    // A coded video sequence starts with a shown KEY_FRAME, not a repeated sequence header alone.
                    return sequence && !body.IsEmpty && (reduced || (body[0] & 0xF0) == 0x10);
                }
            }
            return false;
        }
    }
}
