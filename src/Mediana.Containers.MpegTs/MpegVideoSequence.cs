// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Buffers.Binary;
using Mediana.Core.Metadata;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Containers.MpegTs
{
    internal readonly record struct MpegVideoSequence(bool Mpeg2, FrameRate Rate, VideoStreamMetadata Metadata)
    {
        private static ReadOnlySpan<byte> SequenceStartCode => [0, 0, 1, 0xb3];

        public static bool HasElementarySequence(ReadOnlySpan<byte> data)
        {
            int position = data.IndexOf(SequenceStartCode);
            return position >= 0 && data[..position].IndexOfAnyExcept((byte)0) < 0 &&
                !FindSequenceExtension(data[(position + SequenceStartCode.Length)..]).IsEmpty;
        }

        public static bool HasMpeg1ElementarySequence(ReadOnlySpan<byte> data)
        {
            int position = data.IndexOf(SequenceStartCode);
            if (position < 0 || data[..position].IndexOfAnyExcept((byte)0) >= 0)
            {
                return false;
            }
            ReadOnlySpan<byte> suffix = AfterSequenceHeader(data[(position + SequenceStartCode.Length)..]);
            int prefixEnd = suffix.IndexOf((byte)1);
            return prefixEnd >= 2 && prefixEnd < suffix.Length - 1 &&
                suffix[..prefixEnd].IndexOfAnyExcept((byte)0) < 0 && suffix[prefixEnd + 1] is 0x00 or 0xb2 or 0xb8;
        }

        public static MpegVideoSequence? Read(ReadOnlySpan<byte> data)
        {
            int position = data.IndexOf(SequenceStartCode);
            if (position < 0 || data.Length - position < 12) { return null; }
            ReadOnlySpan<byte> header = data[(position + 4)..];
            int width = header[0] << 4 | header[1] >> 4;
            int height = (header[1] & 15) << 8 | header[2];
            int aspect = header[3] >> 4;
            int rateCode = header[3] & 15;
            (int numerator, int denominator) = ReadRate(rateCode);
            if (width == 0 || height == 0)
            {
                throw new InvalidDataException("Invalid MPEG video sequence dimensions or frame rate.");
            }
            ReadOnlySpan<byte> extension = FindSequenceExtension(header);
            bool mpeg2 = !extension.IsEmpty;
            bool? progressive = true;
            VideoChromaSampling chroma = VideoChromaSampling.Sampling420;
            CodecProfileInfo? profile = null;
            if (mpeg2)
            {
                uint firstBits = BinaryPrimitives.ReadUInt32BigEndian(extension);
                width |= (int)((firstBits >> 15) & 3) << 12;
                height |= (int)((firstBits >> 13) & 3) << 12;
                progressive = ((firstBits >> 19) & 1) != 0;
                chroma = ((firstBits >> 17) & 3) switch
                {
                    1 => VideoChromaSampling.Sampling420,
                    2 => VideoChromaSampling.Sampling422,
                    3 => VideoChromaSampling.Sampling444,
                    _ => throw new InvalidDataException("Invalid MPEG-2 chroma format.")
                };
                int profileAndLevel = (int)((firstBits >> 20) & 0xff);
                if ((profileAndLevel & 0x80) == 0)
                {
                    string? name = (profileAndLevel >> 4) switch
                    {
                        1 => "High",
                        2 => "Spatially Scalable",
                        3 => "SNR Scalable",
                        4 => "Main",
                        5 => "Simple",
                        _ => null
                    };
                    string? level = (profileAndLevel & 15) switch
                    {
                        4 => "High",
                        6 => "High 1440",
                        8 => "Main",
                        10 => "Low",
                        _ => null
                    };
                    if (name is not null) { profile = new(name, level); }
                }
                else
                {
                    profile = profileAndLevel switch
                    {
                        0x82 => new("4:2:2", "High"),
                        0x85 => new("4:2:2", "Main"),
                        _ => null
                    };
                }
                numerator *= 1 + ((extension[5] >> 5) & 3);
                denominator *= 1 + (extension[5] & 31);
            }
            SampleAspectRatio? sar = !mpeg2 ? SampleAspectRatioCode.GetMpeg1(aspect) : aspect switch
            {
                1 => SampleAspectRatio.Square,
                2 => new(4 * height, 3 * width),
                3 => new(16 * height, 9 * width),
                4 => new(221 * height, 100 * width),
                _ => null
            };
            VideoColorInfo? color = mpeg2 ? null : new(Range: ColorRange.Limited, ChromaLocation: ChromaLocation.Center);
            VideoStreamConfiguration description = new(width, height, chroma, 8, 8, progressive, sar, color)
            {
                CodecProfile = profile,
                PixelFormat = chroma switch
                {
                    VideoChromaSampling.Sampling420 => VideoPixelFormat.Yuv420P8,
                    VideoChromaSampling.Sampling422 => VideoPixelFormat.Yuv422P8,
                    VideoChromaSampling.Sampling444 => VideoPixelFormat.Yuv444P8,
                    _ => throw new InvalidOperationException("Unexpected MPEG video chroma sampling.")
                }
            };
            return new(mpeg2, new(numerator, denominator), new([description]));
        }

        public static (int Numerator, int Denominator) ReadRate(int code) => code switch
        {
            1 => (24000, 1001),
            2 => (24, 1),
            3 => (25, 1),
            4 => (30000, 1001),
            5 => (30, 1),
            6 => (50, 1),
            7 => (60000, 1001),
            8 => (60, 1),
            _ => throw new InvalidDataException("Invalid MPEG video sequence dimensions or frame rate.")
        };

        private static ReadOnlySpan<byte> FindSequenceExtension(ReadOnlySpan<byte> data)
        {
            const int ExtensionLength = 6;
            ReadOnlySpan<byte> suffix = AfterSequenceHeader(data);
            int offset = suffix.IndexOf((byte)1);
            if (offset < 2 || offset > suffix.Length - 2 - ExtensionLength ||
                suffix[..offset].IndexOfAnyExcept((byte)0) >= 0 ||
                suffix[offset + 1] != 0xb5 || suffix[offset + 2] >> 4 != 1)
            {
                return [];
            }
            return suffix.Slice(offset + 2, ExtensionLength);
        }

        private static ReadOnlySpan<byte> AfterSequenceHeader(ReadOnlySpan<byte> data)
        {
            const int HeaderLength = 8, MatrixLength = 64;
            if (data.Length < HeaderLength) { return []; }
            int headerEnd = HeaderLength;
            if ((data[HeaderLength - 1] & 2) != 0) { headerEnd += MatrixLength; }
            if (headerEnd > data.Length) { return []; }
            if ((data[headerEnd - 1] & 1) != 0) { headerEnd += MatrixLength; }
            return headerEnd <= data.Length ? data[headerEnd..] : [];
        }
    }
}
