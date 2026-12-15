// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Streaming.Rtp
{
    internal struct RtpAv1Sequence
    {
        private bool hasSequence;
        private bool reduced;

        public bool HasFrame { get; private set; }
        public bool IsKeyFrame { get; private set; }

        public void Observe(int type, ReadOnlySpan<byte> body)
        {
            if (HasFrame)
            {
                return;
            }
            if (type == 1 && !body.IsEmpty)
            {
                hasSequence = true;
                reduced = (body[0] & 8) != 0;
            }
            if (type is 3 or 6)
            {
                // A coded video sequence starts with a shown KEY_FRAME, not a repeated sequence header alone.
                HasFrame = true;
                IsKeyFrame = hasSequence && !body.IsEmpty && (reduced || (body[0] & 0xF0) == 0x10);
            }
        }

        internal static bool StartsWithKeyFrame(int type, ReadOnlySpan<byte> body, Av1ObuReader rest)
        {
            RtpAv1Sequence sequence = new();
            sequence.Observe(type, body);
            while (!sequence.HasFrame && rest.TryRead(out int next, out ReadOnlySpan<byte> payload))
            {
                sequence.Observe(next, payload);
            }
            return sequence.IsKeyFrame;
        }
    }
}
