// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal readonly ref struct Av1FrameUnit(int type, Av1ObuLayer layer, ReadOnlySpan<byte> payload, ReadOnlySpan<byte> following)
    {
        internal int Type { get; } = type;
        internal Av1ObuLayer Layer { get; } = layer;
        internal ReadOnlySpan<byte> Payload { get; } = payload;
        internal ReadOnlySpan<byte> Following { get; } = following;

        internal static Av1FrameUnit Read(ReadOnlySpan<byte> encoded, Av1Configuration? configuration,
            scoped ref Av1SequenceHeader? sequence, CancellationToken cancellationToken)
        {
            Av1ObuReader obus = new(encoded);
            bool hasSequence = false;
            while (obus.TryRead(out int type, out ReadOnlySpan<byte> payload))
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (type)
                {
                    case 1:
                        if (hasSequence)
                        {
                            throw new InvalidDataException("The AV1 access unit contains multiple sequence headers.");
                        }
                        sequence = Av1SequenceHeader.Parse(payload, configuration?.OperatingPointIndex ?? 0);
                        configuration?.Validate(sequence.Value);
                        hasSequence = true;
                        break;
                    case 3:
                    case 6:
                    case 8:
                        return new(type, obus.Layer, payload, encoded[obus.ByteOffset..]);
                    case 4:
                    case 7:
                        throw new InvalidDataException("An AV1 tile group or redundant frame header requires a preceding frame header.");
                }
            }
            throw new InvalidDataException("The AV1 access unit contains no frame.");
        }

        internal void ValidatePicture()
        {
            if (Type == 8)
            {
                throw new NotSupportedException("AV1 tile lists require an Av1TileListDecoder and caller-supplied anchors.");
            }
            if (Payload.IsEmpty)
            {
                throw new InvalidDataException("The AV1 frame OBU is empty.");
            }
        }

        internal void ValidateNoFollowingPictureData(CancellationToken cancellationToken)
        {
            Av1ObuReader obus = new(Following);
            while (obus.TryRead(out int type, out _))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (type is 1 or 2 or 3 or 4 or 6 or 7 or 8)
                {
                    throw new InvalidDataException("The AV1 frame unit contains additional picture data.");
                }
            }
        }
    }
}
