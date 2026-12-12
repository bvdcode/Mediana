// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using System.Numerics;
using Mediana.Core.Video;

namespace Mediana.Containers.Matroska
{
    internal class MatroskaVideoMuxHeader
    {
        internal const uint CuesId = 0x1C53BB6B;
        internal const ulong TrackNumber = 1;
        private const uint SegmentInfoId = 0x1549A966;
        private const uint TracksId = 0x1654AE6B;

        internal long SegmentSizeOffset { get; private set; }
        internal long SegmentStart { get; private set; }
        internal long DurationOffset { get; private set; }
        internal long CuesPositionOffset { get; private set; }

        internal void Write(EbmlOutput ebml, long origin, VideoFormat format, ReadOnlySpan<byte> privateData)
        {
            int header = ebml.BeginMaster(0x1A45DFA3);
            ebml.WriteUnsigned(0x4286, 1); // EBMLVersion.
            ebml.WriteUnsigned(0x42F7, 1); // EBMLReadVersion.
            ebml.WriteUnsigned(0x42F2, 4); // EBMLMaxIDLength.
            ebml.WriteUnsigned(0x42F3, 8); // EBMLMaxSizeLength.
            ebml.WriteText(0x4282, "matroska");
            ebml.WriteUnsigned(0x4287, 4); // DocTypeVersion.
            ebml.WriteUnsigned(0x4285, 2); // DocTypeReadVersion.
            ebml.EndMaster(header);

            SegmentSizeOffset = checked(origin + ebml.BeginMaster(0x18538067));
            int segmentData = ebml.Position;
            SegmentStart = checked(origin + segmentData);
            int seekHead = ebml.BeginMaster(0x114D9B74);
            int infoPosition = WriteSeek(ebml, SegmentInfoId);
            int tracksPosition = WriteSeek(ebml, TracksId);
            CuesPositionOffset = checked(origin + WriteSeek(ebml, CuesId));
            ebml.EndMaster(seekHead);

            ebml.PatchWord(infoPosition, (ulong)(ebml.Position - segmentData));
            int info = ebml.BeginMaster(SegmentInfoId);
            ebml.WriteUnsigned(0x2AD7B1, 1); // Nanosecond ticks.
            ebml.WriteText(0x4D80, "Mediana");
            ebml.WriteText(0x5741, "Mediana");
            DurationOffset = checked(origin + ebml.ReserveWord(0x4489));
            ebml.EndMaster(info);

            ebml.PatchWord(tracksPosition, (ulong)(ebml.Position - segmentData));
            int tracks = ebml.BeginMaster(TracksId);
            int track = ebml.BeginMaster(0xAE);
            ebml.WriteUnsigned(0xD7, TrackNumber);
            ebml.WriteUnsigned(0x73C5, TrackNumber);
            ebml.WriteUnsigned(0x83, 1); // Video track.
            ebml.WriteUnsigned(0x9C, 0); // No lacing.
            ebml.WriteText(0x86, MatroskaStreamFormats.Ffv1CodecId);
            ebml.WriteBinary(0x63A2, privateData);
            WriteVideo(ebml, format);
            ebml.EndMaster(track);
            ebml.EndMaster(tracks);
        }

        private static int WriteSeek(EbmlOutput ebml, uint id)
        {
            int seek = ebml.BeginMaster(0x4DBB);
            Span<byte> target = stackalloc byte[sizeof(uint)];
            BinaryPrimitives.WriteUInt32BigEndian(target, id);
            ebml.WriteBinary(0x53AB, target);
            int position = ebml.ReserveWord(0x53AC);
            ebml.EndMaster(seek);
            return position;
        }

        private static void WriteVideo(EbmlOutput ebml, VideoFormat format)
        {
            int video = ebml.BeginMaster(0xE0);
            ebml.WriteUnsigned(0x9A, 2); // Progressive.
            ebml.WriteUnsigned(0xB0, (ulong)format.Width);
            ebml.WriteUnsigned(0xBA, (ulong)format.Height);
            if (format.SampleAspectRatio is SampleAspectRatio aspect && aspect != SampleAspectRatio.Square)
            {
                ulong width = (ulong)format.Width * (uint)aspect.Numerator;
                ulong height = (ulong)format.Height * (uint)aspect.Denominator;
                ulong divisor = (ulong)BigInteger.GreatestCommonDivisor(width, height);
                ebml.WriteUnsigned(0x54B0, width / divisor);
                ebml.WriteUnsigned(0x54BA, height / divisor);
                ebml.WriteUnsigned(0x54B2, 3); // Display aspect ratio.
            }
            WriteColour(ebml, format);
            ebml.EndMaster(video);
        }

        private static void WriteColour(EbmlOutput ebml, VideoFormat format)
        {
            VideoColorInfo color = format.GetColorInterpretation();
            CicpColorDescription components = new(CicpColorimetry.GetPrimariesCode(color.Primaries),
                CicpColorimetry.GetTransferCode(color.Transfer), CicpColorimetry.GetMatrixCode(color.Matrix),
                color.Range switch
                {
                    ColorRange.Unspecified => null,
                    ColorRange.Limited => false,
                    ColorRange.Full => true,
                    _ => throw new ArgumentOutOfRangeException(nameof(format))
                });
            components = format.ColorDescription?.ResolveCicp(components) ?? components;
            (ulong horizontal, ulong vertical) = color.ChromaLocation switch
            {
                ChromaLocation.Unspecified => (0UL, 0UL),
                ChromaLocation.Left => (1UL, 2UL),
                ChromaLocation.Center => (2UL, 2UL),
                ChromaLocation.TopLeft => (1UL, 1UL),
                ChromaLocation.Top => (2UL, 1UL),
                ChromaLocation.BottomLeft or ChromaLocation.Bottom => throw new NotSupportedException("Matroska cannot represent bottom-aligned chroma siting."),
                _ => throw new ArgumentOutOfRangeException(nameof(format))
            };
            int master = ebml.BeginMaster(0x55B0);
            ebml.WriteUnsigned(0x55B1, checked((ulong)components.Matrix));
            if (format.PixelFormat is PlanarVideoPixelFormat planar)
            {
                ebml.WriteUnsigned(0x55B2, (ulong)planar.BitDepth);
            }
            if (horizontal != 0)
            {
                ebml.WriteUnsigned(0x55B7, horizontal);
                ebml.WriteUnsigned(0x55B8, vertical);
            }
            if (components.FullRange is bool full)
            {
                ebml.WriteUnsigned(0x55B9, full ? 2UL : 1UL);
            }
            ebml.WriteUnsigned(0x55BA, checked((ulong)components.Transfer));
            ebml.WriteUnsigned(0x55BB, checked((ulong)components.Primaries));
            ebml.EndMaster(master);
        }
    }
}
