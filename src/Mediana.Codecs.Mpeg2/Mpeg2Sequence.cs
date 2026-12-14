// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core;
using Mediana.Core.Timing;
using Mediana.Core.Video;
using Mediana.Formats.Video;

namespace Mediana.Codecs.Mpeg2
{
    internal class Mpeg2Sequence
    {
        private int aspectCode;
        private int rateNumerator;
        private int rateDenominator;
        private VideoColorInfo color = new(Range: ColorRange.Limited, ChromaLocation: ChromaLocation.Left);
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Columns => (Width + 15) / 16;
        public bool Progressive { get; private set; }
        public bool LowDelay { get; private set; }
        public int Rows => Progressive ? (Height + 15) / 16 : 2 * ((Height + 31) / 32);
        public int PictureRows(bool field) => field ? Rows / 2 : Rows;
        public int LumaStride => Columns * 16;
        public int ChromaStride => Columns * 8;
        public int ChromaVerticalShift { get; private set; } = 1;
        public int ChromaBlockHeight => 16 >> ChromaVerticalShift;
        public int LumaBytes => checked(LumaStride * Rows * 16);
        public int ChromaBytes => checked(ChromaStride * Rows * ChromaBlockHeight);
        public int SurfaceBytes => checked(LumaBytes + 2 * ChromaBytes);
        public VideoPixelFormat PixelFormat { get; private set; } = VideoPixelFormat.Yuv420P8;
        public bool Extended { get; private set; }
        public Mpeg2Quantization Quantization { get; } = new();
        public MediaDuration FrameDuration => new(1, new(rateDenominator, rateNumerator));
        public TimeBase FieldClock => new(rateDenominator, checked(2 * rateNumerator));

        public static Mpeg2Sequence Read(ReadOnlySpan<byte> payload, bool mpeg1 = false)
        {
            Mpeg2BitReader bits = new(payload);
            Mpeg2Sequence sequence = new()
            {
                Width = bits.Read(12),
                Height = bits.Read(12),
                aspectCode = bits.Read(4)
            };
            (sequence.rateNumerator, sequence.rateDenominator) = bits.Read(4) switch
            {
                1 => (24000, 1001),
                2 => (24, 1),
                3 => (25, 1),
                4 => (30000, 1001),
                5 => (30, 1),
                6 => (50, 1),
                7 => (60000, 1001),
                8 => (60, 1),
                _ => throw new InvalidDataException("Invalid MPEG-2 sequence frame rate.")
            };
            bits.Skip(18);
            bits.ReadMarker();
            bits.Skip(11);
            sequence.Quantization.ReadSequenceMatrices(ref bits);
            if (mpeg1)
            {
                if (sequence.Width == 0 || sequence.Height == 0)
                {
                    throw new InvalidDataException("The MPEG-1 sequence dimensions must be positive.");
                }
                sequence.Progressive = true;
                sequence.color = sequence.color with { ChromaLocation = ChromaLocation.Center };
            }
            return sequence;
        }

        public void ReadExtension(scoped ref Mpeg2BitReader bits)
        {
            if (Extended) { throw new InvalidDataException("Duplicate MPEG-2 sequence extension."); }
            int profile = bits.Read(8);
            Progressive = bits.Flag();
            int chroma = bits.Read(2);
            Width |= bits.Read(2) << 12;
            Height |= bits.Read(2) << 12;
            bits.Skip(12);
            bits.ReadMarker();
            bits.Skip(8);
            LowDelay = bits.Flag();
            rateNumerator *= bits.Read(2) + 1;
            rateDenominator *= bits.Read(5) + 1;
            if (Width == 0 || Height == 0) { throw new InvalidDataException("Invalid MPEG-2 sequence dimensions."); }
            switch (chroma)
            {
                case 1 when (profile & 0xf0) is 0x40 or 0x50:
                    break;
                case 2 when profile is 0x82 or 0x85:
                    ChromaVerticalShift = 0;
                    PixelFormat = VideoPixelFormat.Yuv422P8;
                    break;
                default:
                    throw new NotSupportedException("MPEG-2 decoding supports 4:2:0 Simple/Main and 4:2:2 profile video.");
            }
            Extended = true;
        }

        public void ReadDisplayExtension(scoped ref Mpeg2BitReader bits)
        {
            bits.Skip(3);
            if (bits.Flag())
            {
                color = color with
                {
                    Primaries = CicpColorimetry.GetPrimaries(bits.Read(8)),
                    Transfer = CicpColorimetry.GetTransfer(bits.Read(8)),
                    Matrix = CicpColorimetry.GetMatrix(bits.Read(8))
                };
            }
            bits.Skip(14);
            bits.ReadMarker();
            bits.Skip(14);
        }

        public VideoFormat Format(EncodedStreamInfo stream, VideoScanMode scanMode)
        {
            SampleAspectRatio? ratio = !Extended ? SampleAspectRatioCode.GetMpeg1(aspectCode) : aspectCode switch
            {
                1 => SampleAspectRatio.Square,
                2 => new(checked(4 * Height), checked(3 * Width)),
                3 => new(checked(16 * Height), checked(9 * Width)),
                4 => new(checked(221 * Height), checked(100 * Width)),
                _ => null
            };
            return new(Width, Height, PixelFormat, color,
                stream.AspectRatioDescription?.Resolve(ratio) ?? ratio, stream.ColorDescription, scanMode);
        }

        public PlaneLayout[] Planes(VideoFormat format)
        {
            PlaneLayout[] layout = format.CreateTightLayout();
            layout[0] = new(0, LumaStride, layout[0].RowBytes, layout[0].Height);
            layout[1] = new(LumaBytes, ChromaStride, layout[1].RowBytes, layout[1].Height);
            layout[2] = new(LumaBytes + ChromaBytes, ChromaStride, layout[2].RowBytes, layout[2].Height);
            return layout;
        }
    }
}
