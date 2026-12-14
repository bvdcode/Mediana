// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Memory;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Vc3
{
    internal class Vc3PictureDecoder(EncodedStreamInfo stream, MediaBufferAllocator allocator)
    {
        internal VideoFrame Decode(MediaPacket packet, CancellationToken token)
        {
            ReadOnlySpan<byte> bytes = packet.Data.Span;
            Vc3CodingUnitHeader first = Vc3CodingUnitHeader.Read(bytes);
            ReadOnlySpan<byte> firstUnit = first.ReadUnit(bytes, token);
            bool separateMatte = stream.Format == StreamFormats.Vc3WithAvidAlpha && !first.HasAlpha;
            ReadOnlySpan<byte> secondUnit = [];
            Vc3CodingUnitHeader second = default;
            if (separateMatte)
            {
                int colorBytes = firstUnit.Length;
                if (first.IsInterlaced || bytes.Length != 2L * colorBytes + sizeof(uint) ||
                    BinaryPrimitives.ReadUInt32BigEndian(bytes[^sizeof(uint)..]) != colorBytes)
                {
                    throw new InvalidDataException("The Avid VC-3 matte offset or picture size is invalid.");
                }
                secondUnit = bytes.Slice(colorBytes, colorBytes);
                second = Vc3CodingUnitHeader.Read(secondUnit);
                secondUnit = second.ReadUnit(secondUnit, token);
                ValidateMatte(first, second);
            }
            else if (first.Profile.SeparateFields)
            {
                secondUnit = bytes[firstUnit.Length..];
                second = Vc3CodingUnitHeader.Read(secondUnit);
                secondUnit = second.ReadUnit(secondUnit, token);
                ValidateFields(first, second);
            }
            int trailerBytes = separateMatte ? sizeof(uint) : 0;
            if ((long)firstUnit.Length + secondUnit.Length + trailerBytes != bytes.Length)
            {
                throw new InvalidDataException("A VC-3 packet must contain exactly one complete picture.");
            }
            if ((first.HasAlpha && first.PremultipliedAlpha) || (first.LosslessAlpha && first.Precision == 8))
            {
                throw new NotSupportedException("The VC-3 picture uses an unsupported alpha representation.");
            }

            Vc3PictureLayout picture = new(first, stream, separateMatte);
            using WritableMediaBuffer pixels = allocator.Allocate(picture.Bytes);
            Vc3UnitDecoder.Decode(firstUnit, first, picture, pixels.Span, token);
            if (!secondUnit.IsEmpty)
            {
                Vc3UnitDecoder.Decode(secondUnit, second, picture, pixels.Span, token, matte: separateMatte);
            }
            using MediaBuffer buffer = pixels.Publish();
            return new(picture.Format, buffer, picture.Planes, packet.PresentationTime ?? packet.DecodeTime, packet.Duration);
        }

        private static void ValidateMatte(Vc3CodingUnitHeader color, Vc3CodingUnitHeader matte)
        {
            if (color.Profile.Id != matte.Profile.Id || color.Width != matte.Width || color.UnitHeight != matte.UnitHeight ||
                color.Precision != matte.Precision || matte.IsRgb || matte.IsInterlaced || matte.HasAlpha)
            {
                throw new InvalidDataException("The Avid VC-3 matte geometry disagrees with the color picture.");
            }
        }

        private static void ValidateFields(Vc3CodingUnitHeader first, Vc3CodingUnitHeader second)
        {
            if (first.Profile.Id != second.Profile.Id || first.Width != second.Width || first.UnitHeight != second.UnitHeight ||
                first.Sampling != second.Sampling || first.Precision != second.Precision || first.FieldCountCode == second.FieldCountCode ||
                first.HasAlpha != second.HasAlpha || first.LosslessAlpha != second.LosslessAlpha ||
                first.PremultipliedAlpha != second.PremultipliedAlpha || first.Color != second.Color)
            {
                throw new InvalidDataException("The VC-3 coding units do not describe complementary picture fields.");
            }
        }
    }
}
