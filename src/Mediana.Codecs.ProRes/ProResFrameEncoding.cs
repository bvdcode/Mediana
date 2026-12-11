// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Memory;
using Mediana.Core.Timing;
using Mediana.Core.Video;

namespace Mediana.Codecs.ProRes
{
    internal class ProResFrameEncoding
    {
        private const int FramePrefixSize = 28;
        private const int FrameHeaderSize = 20;
        private const int PictureHeaderSize = 8;
        private const int MaximumSliceBytes = ushort.MaxValue;
        private readonly ProResSliceEncoding slices;
        private readonly byte[] frameHeader = new byte[FramePrefixSize];
        private readonly int columns;
        private readonly int rows;
        private readonly int sliceCount;
        private int preferredCapacity;

        internal ProResFrameEncoding(VideoFormat format, VideoColorInfo color, int quantizationIndex)
        {
            columns = ProResSliceLayout.Macroblocks(format.Width);
            rows = ProResSliceLayout.Macroblocks(format.Height);
            sliceCount = ProResSliceLayout.Count(columns, rows, ProResSliceLayout.MaximumSliceWidth);
            slices = new(quantizationIndex);
            preferredCapacity = (int)Math.Clamp((long)format.Width * format.Height / 4, 4096, 262144);
            "icpf"u8.CopyTo(frameHeader.AsSpan(4));
            BinaryPrimitives.WriteUInt16BigEndian(frameHeader.AsSpan(8), FrameHeaderSize);
            "mdna"u8.CopyTo(frameHeader.AsSpan(12));
            BinaryPrimitives.WriteUInt16BigEndian(frameHeader.AsSpan(16), (ushort)format.Width);
            BinaryPrimitives.WriteUInt16BigEndian(frameHeader.AsSpan(18), (ushort)format.Height);
            frameHeader[20] = 2 << 6;
            frameHeader[21] = checked((byte)(AspectCode(format) << 4));
            frameHeader[22] = checked((byte)CicpColorimetry.GetPrimariesCode(color.Primaries));
            frameHeader[23] = checked((byte)CicpColorimetry.GetTransferCode(color.Transfer));
            frameHeader[24] = checked((byte)CicpColorimetry.GetMatrixCode(color.Matrix));
        }

        internal MediaBuffer Encode(VideoFrame frame, MediaBufferAllocator allocator, CancellationToken cancellationToken)
        {
            using MediaBufferBuilder output = new(allocator);
            int tableOffset = FramePrefixSize + PictureHeaderSize;
            Span<byte> header = output.Append(tableOffset + sliceCount * sizeof(ushort), preferredCapacity);
            frameHeader.CopyTo(header);
            header[21] |= (byte)FrameRateCode(frame.Duration);
            Span<byte> picture = header[FramePrefixSize..tableOffset];
            picture[0] = PictureHeaderSize << 3;
            BinaryPrimitives.WriteUInt16BigEndian(picture[5..], (ushort)(sliceCount <= ushort.MaxValue ? sliceCount : 0));
            picture[7] = ProResSliceLayout.MaximumSliceWidthLog << 4;

            using (WritableMediaBuffer workspace = allocator.Allocate(MaximumSliceBytes))
            {
                Span<byte> scratch = workspace.Span;
                int tablePosition = tableOffset;
                for (int row = 0; row < rows; row++)
                {
                    for (int column = 0; column < columns;)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int macroblocks = ProResSliceLayout.SliceWidth(columns - column, ProResSliceLayout.MaximumSliceWidth);
                        int length = slices.Encode(frame, column * ProResSliceLayout.MacroblockSide,
                            row * ProResSliceLayout.MacroblockSide, macroblocks, scratch);
                        scratch[..length].CopyTo(output.Append(length, preferredCapacity));
                        BinaryPrimitives.WriteUInt16BigEndian(output.Written[tablePosition..], (ushort)length);
                        tablePosition += sizeof(ushort);
                        column += macroblocks;
                    }
                }
            }
            int frameSize = output.Length;
            BinaryPrimitives.WriteUInt32BigEndian(output.Written, (uint)frameSize);
            BinaryPrimitives.WriteUInt32BigEndian(output.Written[(FramePrefixSize + 1)..], (uint)(frameSize - FramePrefixSize));
            MediaBuffer result = output.Publish();
            preferredCapacity = (int)Math.Min(int.MaxValue, (long)frameSize * 9 / 8);
            return result;
        }

        private static int AspectCode(VideoFormat format)
        {
            if (format.SampleAspectRatio is not SampleAspectRatio aspect) { return 0; }
            if (aspect == SampleAspectRatio.Square) { return 1; }
            long width = (long)format.Width * aspect.Numerator;
            long height = (long)format.Height * aspect.Denominator;
            if (width * 3 == height * 4) { return 2; }
            return width * 9 == height * 16 ? 3 : 0;
        }

        private static int FrameRateCode(MediaDuration? duration)
        {
            if (duration is not MediaDuration interval || interval.Value == 0) { return 0; }
            Int128 denominator = (Int128)interval.Value * interval.TimeBase.Numerator;
            Int128 numerator = interval.TimeBase.Denominator;
            ReadOnlySpan<int> rates = [24000, 24, 25, 30000, 30, 50, 60000, 60, 100, 120000, 120];
            for (int index = 0; index < rates.Length; index++)
            {
                int divisor = rates[index] >= 1000 ? 1001 : 1;
                if (denominator * rates[index] == numerator * divisor) { return index + 1; }
            }
            return 0;
        }
    }
}
