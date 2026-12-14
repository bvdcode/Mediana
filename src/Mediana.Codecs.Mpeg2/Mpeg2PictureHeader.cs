// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Core.Video;

namespace Mediana.Codecs.Mpeg2
{
    internal class Mpeg2PictureHeader(Mpeg2PictureKind kind, int temporalReference)
    {
        public Mpeg2PictureKind Kind { get; } = kind;
        public int TemporalReference { get; } = temporalReference;
        public int DcPrecision { get; private set; }
        public int ForwardHorizontal { get; private set; }
        public int ForwardVertical { get; private set; }
        public int BackwardHorizontal { get; private set; }
        public int BackwardVertical { get; private set; }
        public bool FullPelForward { get; private set; }
        public bool FullPelBackward { get; private set; }
        public bool NonlinearQuantizer { get; private set; }
        public bool AlternateIntraVlc { get; private set; }
        public bool AlternateScan { get; private set; }
        public bool ConcealmentVectors { get; private set; }
        public bool TopFieldFirst { get; private set; }
        public bool FramePrediction { get; private set; }
        public bool RepeatFirstField { get; private set; }
        public VideoFieldParity? Field { get; private set; }
        public VideoScanMode ScanMode { get; private set; }
        public bool HasCodingExtension { get; private set; }

        public static Mpeg2PictureHeader Read(ReadOnlySpan<byte> payload, bool mpeg1 = false)
        {
            Mpeg2BitReader bits = new(payload);
            int temporalReference = bits.Read(10);
            Mpeg2PictureKind kind = bits.Read(3) switch
            {
                1 => Mpeg2PictureKind.Intra,
                2 => Mpeg2PictureKind.Predictive,
                3 => Mpeg2PictureKind.Bidirectional,
                _ => throw new InvalidDataException("Invalid MPEG-2 picture coding type.")
            };
            bits.Skip(16);
            Mpeg2PictureHeader result = new(kind, temporalReference);
            if (kind is Mpeg2PictureKind.Predictive or Mpeg2PictureKind.Bidirectional)
            {
                bool fullPel = bits.Flag();
                int code = bits.Read(3);
                if (mpeg1)
                {
                    result.FullPelForward = fullPel;
                    result.ForwardHorizontal = result.ForwardVertical = RequireMpeg1MotionCode(code);
                }
            }
            if (kind == Mpeg2PictureKind.Bidirectional)
            {
                bool fullPel = bits.Flag();
                int code = bits.Read(3);
                if (mpeg1)
                {
                    result.FullPelBackward = fullPel;
                    result.BackwardHorizontal = result.BackwardVertical = RequireMpeg1MotionCode(code);
                }
            }
            while (bits.Flag()) { bits.Skip(8); }
            if (mpeg1)
            {
                result.FramePrediction = true;
                result.ScanMode = VideoScanMode.Progressive;
            }
            return result;
        }

        private static int RequireMpeg1MotionCode(int code) => code != 0 ? code
            : throw new InvalidDataException("The MPEG-1 motion f_code is zero.");

        public void ReadCodingExtension(scoped ref Mpeg2BitReader bits, bool progressiveSequence)
        {
            if (HasCodingExtension) { throw new InvalidDataException("Duplicate MPEG-2 picture coding extension."); }
            ForwardHorizontal = bits.Read(4);
            ForwardVertical = bits.Read(4);
            BackwardHorizontal = bits.Read(4);
            BackwardVertical = bits.Read(4);
            DcPrecision = bits.Read(2);
            Field = bits.Read(2) switch
            {
                1 => VideoFieldParity.Top,
                2 => VideoFieldParity.Bottom,
                3 => null,
                _ => throw new InvalidDataException("The MPEG-2 picture structure is reserved.")
            };
            TopFieldFirst = bits.Flag();
            FramePrediction = bits.Flag();
            ConcealmentVectors = bits.Flag();
            NonlinearQuantizer = bits.Flag();
            AlternateIntraVlc = bits.Flag();
            AlternateScan = bits.Flag();
            RepeatFirstField = bits.Flag();
            bits.Skip(1);
            bool progressive = bits.Flag();
            if (Field is not null && (progressiveSequence || progressive || FramePrediction || RepeatFirstField) ||
                RepeatFirstField && !progressive)
            {
                throw new InvalidDataException("The MPEG-2 picture coding flags contradict the picture or sequence structure.");
            }
            ScanMode = progressive ? VideoScanMode.Progressive : TopFieldFirst ? VideoScanMode.TopFieldFirst : VideoScanMode.BottomFieldFirst;
            HasCodingExtension = true;
        }
    }
}
