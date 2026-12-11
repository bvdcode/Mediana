// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Memory;

namespace Mediana.Codecs.Av1
{
    internal partial class Av1PictureDecoder(MediaBufferAllocator allocator, Av1Configuration? configuration = null,
        int? maximumPicturePixels = null) : IDisposable
    {
        private readonly Av1ReferencePictures references = new();
        private Av1SequenceHeader? savedSequence = configuration?.Sequence;

        internal Av1Picture Decode(ReadOnlySpan<byte> encoded, CancellationToken cancellationToken = default) =>
            DecodeSelected(encoded, out _, cancellationToken) ?? throw new InvalidDataException("The AV1 frame is outside the selected operating point.");

        internal Av1Picture? DecodeSelected(ReadOnlySpan<byte> encoded, out Av1ObuLayer layer, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(allocator);
            cancellationToken.ThrowIfCancellationRequested();
            Av1SequenceHeader? sequence = savedSequence;
            Av1FrameUnit unit = Av1FrameUnit.Read(encoded, configuration, ref sequence, cancellationToken);
            layer = unit.Layer;
            if (sequence is not Av1SequenceHeader geometry)
            {
                throw new InvalidDataException("The AV1 access unit is missing its sequence configuration.");
            }
            if (!layer.IsSelected(geometry.OperatingPointIdc))
            {
                savedSequence = sequence;
                return null;
            }
            unit.ValidatePicture();
            bool separateHeader = unit.Type == 3;
            ReadOnlySpan<byte> frame = unit.Payload;
            if (!geometry.Tools.ReducedStillPicture && (frame[0] & 128) != 0)
            {
                if (!separateHeader || sequence != savedSequence)
                {
                    throw new InvalidDataException("AV1 reference display requires an unchanged non-reduced sequence.");
                }
                unit.ValidateNoFollowingPictureData(cancellationToken);
                Av1BitReader bits = new(frame);
                _ = bits.Flag();
                int reference = bits.Read(3);
                uint? presentationTime = geometry.Timing?.ReadPresentationTime(ref bits);
                if (geometry.Tools.FrameIdBits != 0 && bits.Read(geometry.Tools.FrameIdBits) != references.Get(reference).Header.FrameId)
                {
                    throw new InvalidDataException("The AV1 reference display identifier does not match.");
                }
                bits.Finish();
                return references.Show(reference, new(presentationTime, null));
            }
            if (!separateHeader) { unit.ValidateNoFollowingPictureData(cancellationToken); }
            Av1FrameHeader header = Av1FrameHeader.Parse(frame, geometry, references, separateHeader, layer);
            if (maximumPicturePixels is int limit && (long)header.PixelGeometry.Width * header.PixelGeometry.Height > limit)
            {
                throw new InvalidDataException("The AV1 picture exceeds the declared pixel extent.");
            }
            ReadOnlySpan<byte> tileData = separateHeader ? unit.Following : frame[header.TileOffset..];
            ReadOnlySpan<byte> primaryHeader = separateHeader ? frame : default;
            Av1Picture picture = header.Geometry.BitDepth switch
            {
                8 => Reconstruct<byte>(header, tileData, primaryHeader, layer, cancellationToken),
                10 or 12 => Reconstruct<ushort>(header, tileData, primaryHeader, layer, cancellationToken),
                _ => throw new InvalidDataException("The AV1 sample depth is invalid.")
            };
            savedSequence = sequence;
            return picture;
        }
        public void Dispose() => references.Dispose();
    }
}
