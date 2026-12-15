// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core;
using Mediana.Core.Metadata;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats;
using Mediana.Formats.Audio;
using Mediana.Formats.Video;

namespace Mediana.Containers.Mxf
{
    internal record MxfEssence(string Codec, EncodedStreamFormat Format, TimeBase Clock,
        StreamMetadata? Metadata, bool IsIntra = false, bool IsD10Sound = false)
    {
        internal bool IsAvc => Format == StreamFormats.AvcAnnexBAccessUnit;

        internal static MxfEssence Read(MxfLocalSet descriptor, TimeBase clock, uint trackNumber)
        {
            if (descriptor.Has(0x3d07))
            {
                return Sound(descriptor, trackNumber);
            }
            ReadOnlySpan<byte> label = descriptor.Get(0x3201, 16);
            if ((BinaryPrimitives.ReadUInt64BigEndian(label) >> 8) != 0x060e2b34040101)
            {
                throw new InvalidDataException("Invalid MXF picture coding label.");
            }
            ulong coding = BinaryPrimitives.ReadUInt64BigEndian(label[8..]) >> 16;
            VideoStreamMetadata? metadata = PictureMetadata(descriptor);
            return coding switch
            {
                0x040102020131 or 0x040102020132 => new("h264", StreamFormats.AvcAnnexBAccessUnit, clock, metadata),
                0x040102020101 or 0x040102020102 or 0x040102020103 or 0x040102020104 or 0x040102020105 =>
                    new("mpeg2video", StreamFormats.Mpeg2Picture, clock, metadata,
                        trackNumber >> 24 == 5 || label[14] is 0x10 or 0x02),
                0x040102020306 or 0x0e0402010211 => new(ProResFrameHeader.CodecId, StreamFormats.ProRes, clock, metadata, true),
                0x040102020302 or 0x0e0402010204 => new(Vc3CodingUnitHeader.CodecId, StreamFormats.Vc3, clock, metadata, true),
                0x040102020301 => new("jpeg2000", new("none", "jpeg2000.codestream", EncodedPacketBoundary.AccessUnit),
                    clock, metadata, true),
                _ when coding >> 8 == 0x0401020202 => new(DvFrameHeader.CodecId, StreamFormats.Dv, clock, metadata, true),
                _ when coding >> 8 == 0x0401020271 => new(Vc3CodingUnitHeader.CodecId, StreamFormats.Vc3, clock, metadata, true),
                _ => throw new NotSupportedException($"Unsupported MXF picture coding label {Convert.ToHexString(label)}.")
            };
        }

        private static MxfEssence Sound(MxfLocalSet descriptor, uint number)
        {
            bool d10 = number >> 24 == 6;
            if (descriptor.Has(0x3d06))
            {
                ReadOnlySpan<byte> label = descriptor.Get(0x3d06, 16);
                ulong sound = BinaryPrimitives.ReadUInt64BigEndian(label[8..]) >> 24;
                if (sound is not (0x0402020100 or 0x040202017f))
                {
                    throw new NotSupportedException($"Unsupported MXF sound coding label {Convert.ToHexString(label)}.");
                }
            }
            else if (!d10 && descriptor.Kind is not (0x47 or 0x48))
            {
                throw new NotSupportedException("Expected an MXF Wave or AES3 sound descriptor.");
            }
            TimeBase clock = descriptor.Clock(0x3d03);
            uint channels = descriptor.UInt32(0x3d07);
            uint bits = descriptor.UInt32(0x3d01);
            if (clock.Numerator != 1 || channels is 0 or > ushort.MaxValue || bits is not (16 or 24 or 32) ||
                d10 && (channels > 8 || bits == 32))
            {
                throw new NotSupportedException("Unsupported MXF PCM sampling parameters.");
            }
            PcmSampleBlockFormat pcm = new(clock.Denominator, (int)channels, (int)bits, false, false);
            if (descriptor.Has(0x3d0a) && BinaryPrimitives.ReadUInt16BigEndian(descriptor.Get(0x3d0a, 2)) != pcm.BlockAlignment)
            {
                throw new InvalidDataException("Inconsistent MXF PCM block alignment.");
            }
            return new(PcmConfiguration.CodecId, pcm, clock, pcm.GetMetadata(), IsD10Sound: d10);
        }

        private static VideoStreamMetadata? PictureMetadata(MxfLocalSet descriptor)
        {
            if (!descriptor.Has(0x3301) || !descriptor.Has(0x3302) || !descriptor.Has(0x3308)) { return null; }
            VideoChromaSampling? chroma = (descriptor.UInt32(0x3302), descriptor.UInt32(0x3308)) switch
            {
                (1, 1) => VideoChromaSampling.Sampling444,
                (2, 1) => VideoChromaSampling.Sampling422,
                (2, 2) => VideoChromaSampling.Sampling420,
                (4, 1) => VideoChromaSampling.Sampling411,
                (1, 2) => VideoChromaSampling.Sampling440,
                _ => null
            };
            if (chroma is null) { return null; }
            int depth = checked((int)descriptor.UInt32(0x3301));
            int width = checked((int)descriptor.UInt32(descriptor.Has(0x3205) ? (ushort)0x3205 : (ushort)0x3203));
            int height = checked((int)descriptor.UInt32(descriptor.Has(0x3204) ? (ushort)0x3204 : (ushort)0x3202));
            byte layout = descriptor.Get(0x320c, 1)[0];
            if (layout == 1) { height = checked(height * 2); }
            if (width == 0 || height == 0 || depth == 0) { return null; }
            SampleAspectRatio? aspect = null;
            if (descriptor.Has(0x320e))
            {
                TimeBase ratio = descriptor.Clock(0x320e);
                aspect = new(checked(ratio.Denominator * height), checked(ratio.Numerator * width));
            }
            return new([new(width, height, chroma.Value, depth, depth, layout == 0, aspect)]);
        }
    }
}
