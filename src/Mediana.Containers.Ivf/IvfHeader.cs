// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;

namespace Mediana.Containers.Ivf
{
    internal readonly record struct IvfHeader(EncodedStreamInfo Stream, ushort Width, ushort Height, uint LengthField)
    {
        internal const int Size = 32;
        private const uint Vp8FourCc = 0x30385056;
        private const uint Vp9FourCc = 0x30395056;
        private const uint Av1FourCc = 0x31305641;

        internal static IvfHeader Read(ReadOnlySpan<byte> data)
        {
            if (!data.StartsWith("DKIF"u8))
            {
                throw new InvalidDataException("The IVF header signature is invalid.");
            }
            if (BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) != 0 ||
                BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) != Size)
            {
                throw new NotSupportedException("The IVF header version or size is unsupported.");
            }
            uint fourCc = BinaryPrimitives.ReadUInt32LittleEndian(data[8..]);
            (string codec, EncodedStreamFormat format) = fourCc switch
            {
                Vp8FourCc => ("vp8", StreamFormats.Vp8),
                Vp9FourCc => ("vp9", StreamFormats.Vp9),
                Av1FourCc => ("av1", StreamFormats.Av1InBand),
                _ => throw new NotSupportedException("The IVF video codec is unsupported.")
            };
            uint rate = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
            uint scale = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
            if (rate == 0 || scale == 0)
            {
                throw new InvalidDataException("The IVF time base must contain two positive terms.");
            }
            uint divisor = (uint)BigInteger.GreatestCommonDivisor(rate, scale);
            rate /= divisor;
            scale /= divisor;
            if (rate > int.MaxValue || scale > int.MaxValue)
            {
                throw new NotSupportedException("The exact IVF time base exceeds the supported clock range.");
            }
            EncodedStreamInfo stream = new(0, MediaKind.Video, codec, format, new((int)scale, (int)rate),
                displayMatrix: VideoDisplayMatrix.Identity)
            {
                CodecFourCc = fourCc
            };
            return new(stream, BinaryPrimitives.ReadUInt16LittleEndian(data[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(data[14..]), BinaryPrimitives.ReadUInt32LittleEndian(data[24..]));
        }
    }
}
