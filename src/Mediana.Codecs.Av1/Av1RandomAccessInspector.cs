// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;

namespace Mediana.Codecs.Av1
{
    internal class Av1RandomAccessInspector(int streamIndex, Av1Configuration configuration) : IRandomAccessInspector
    {
        private readonly Av1ReferencePictures emptyReferences = new();

        public bool IsRandomAccess(MediaPacket packet, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(packet);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet.StreamIndex != streamIndex)
            {
                throw new ArgumentException("The packet belongs to a different AV1 stream.", nameof(packet));
            }
            Av1SequenceHeader? sequence = configuration.Sequence;
            Av1FrameUnitReader units = new(packet.Data.Span);
            bool hasFrame = false;
            while (units.TryRead(out ReadOnlySpan<byte> encoded, cancellationToken))
            {
                hasFrame = true;
                Av1FrameUnit unit = Av1FrameUnit.Read(encoded, configuration, ref sequence, cancellationToken);
                if (sequence is not Av1SequenceHeader geometry)
                {
                    unit.ValidatePicture();
                    return false;
                }
                if (unit.Layer.IsSelected(geometry.OperatingPointIdc))
                {
                    return IsRandomAccess(unit, geometry, cancellationToken);
                }
            }
            if (!hasFrame)
            {
                throw new InvalidDataException("The AV1 access unit contains no frame.");
            }
            return false;
        }

        private bool IsRandomAccess(Av1FrameUnit unit, Av1SequenceHeader geometry, CancellationToken cancellationToken)
        {
            unit.ValidatePicture();
            bool separateHeader = unit.Type == 3;
            Av1BitReader bits = new(unit.Payload);
            if (!geometry.Tools.ReducedStillPicture)
            {
                if (bits.Flag())
                {
                    if (!separateHeader)
                    {
                        throw new InvalidDataException("An AV1 frame OBU must not use show-existing syntax.");
                    }
                    return false;
                }
                if ((Av1FrameType)bits.Read(2) != Av1FrameType.Key) { return false; }
            }
            Av1FrameHeader header = Av1FrameHeader.Parse(unit.Payload, geometry, emptyReferences, separateHeader, unit.Layer);
            ReadOnlySpan<byte> body = separateHeader ? unit.Following : unit.Payload[header.TileOffset..];
            ReadOnlySpan<byte> originalHeader = separateHeader ? unit.Payload : default;
            Av1TilePayloadReader tiles = new(body, header.Tiles, !separateHeader, originalHeader, unit.Layer);
            while (tiles.TryRead(out _, out _, cancellationToken))
            {
            }
            return header.RefreshReferences == Av1ReferencePictures.All;
        }
    }
}
