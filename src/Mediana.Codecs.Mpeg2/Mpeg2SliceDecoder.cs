// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Codecs.Transforms;
using Mediana.Core.Video;

namespace Mediana.Codecs.Mpeg2
{
    internal ref struct Mpeg2SliceDecoder(Mpeg2Sequence sequence, Mpeg2PictureHeader picture,
        Span<byte> pixels, ReadOnlySpan<byte> forward, ReadOnlySpan<byte> backward, bool secondField)
    {
        private readonly Span<byte> pixels = pixels;
        private readonly ReadOnlySpan<byte> forward = forward;
        private readonly ReadOnlySpan<byte> backward = backward;
        private readonly bool fieldPicture = picture.Field is not null;
        private readonly int parity = picture.Field is VideoFieldParity.Bottom ? 1 : 0;
        private Mpeg2MotionPredictor forwardPrediction;
        private Mpeg2MotionPredictor backwardPrediction;
        private Mpeg2MacroblockFlags previousFlags;
        private int stateY;
        private int stateCb;
        private int stateCr;
        private int scale;

        public int Read(int vertical, ReadOnlySpan<byte> payload, int nextMacroblock, CancellationToken token)
        {
            Mpeg2BitReader bits = new(payload);
            if (sequence.Height > 2800) { vertical += bits.Read(3) << 7; }
            int rows = sequence.PictureRows(fieldPicture);
            if (vertical > rows) { throw new InvalidDataException("The MPEG-2 slice starts outside the picture."); }
            scale = Mpeg2Quantization.ReadScale(ref bits, picture.NonlinearQuantizer);
            if (bits.Flag())
            {
                bits.Skip(8);
                while (bits.Flag()) { bits.Skip(8); }
            }
            ResetDc();
            int total = checked(sequence.Columns * rows);
            int address = checked((vertical - 1) * sequence.Columns - 1 + ReadIncrement(ref bits, sequence.Columns));
            if (address != nextMacroblock)
            {
                throw new InvalidDataException("MPEG-2 slices are not contiguous in macroblock order.");
            }
            int count = 0;
            Span<int> coefficients = stackalloc int[64];
            while (true)
            {
                if ((count++ & 15) == 0) { token.ThrowIfCancellationRequested(); }
                ReadMacroblock(ref bits, address, coefficients);
                address++;
                if (bits.AtSliceEnd()) { return address; }
                int advance = ReadIncrement(ref bits, total - address);
                int end = checked(address + advance - 1);
                while (address < end)
                {
                    token.ThrowIfCancellationRequested();
                    PredictSkipped(address++);
                }
            }
        }

        private void ReadMacroblock(scoped ref Mpeg2BitReader bits, int address, scoped Span<int> coefficients)
        {
            Mpeg2Vlc types = picture.Kind switch
            {
                Mpeg2PictureKind.Intra => Mpeg2Tables.IntraMacroblock,
                Mpeg2PictureKind.Predictive => Mpeg2Tables.PredictiveMacroblock,
                Mpeg2PictureKind.Bidirectional => Mpeg2Tables.BidirectionalMacroblock,
                _ => throw new InvalidOperationException("Unexpected MPEG-2 picture type.")
            };
            Mpeg2MacroblockFlags flags = (Mpeg2MacroblockFlags)types.Read(ref bits);
            Mpeg2MotionMode motion = ReadMotion(ref bits, flags);
            bool fieldDct = !fieldPicture && !picture.FramePrediction &&
                (flags & (Mpeg2MacroblockFlags.Intra | Mpeg2MacroblockFlags.Pattern)) != 0 && bits.Flag();
            if ((flags & Mpeg2MacroblockFlags.Quantizer) != 0)
            {
                scale = Mpeg2Quantization.ReadScale(ref bits, picture.NonlinearQuantizer);
            }
            bool intra = (flags & Mpeg2MacroblockFlags.Intra) != 0;
            if (intra)
            {
                if (picture.ConcealmentVectors)
                {
                    ReadPrediction(ref bits, ref forwardPrediction, motion, picture.ForwardHorizontal, picture.ForwardVertical);
                    bits.ReadMarker();
                }
                else
                {
                    forwardPrediction = backwardPrediction = default;
                }
            }
            else
            {
                if ((flags & Mpeg2MacroblockFlags.Forward) != 0)
                {
                    ReadPrediction(ref bits, ref forwardPrediction, motion, picture.ForwardHorizontal, picture.ForwardVertical);
                }
                if ((flags & Mpeg2MacroblockFlags.Backward) != 0)
                {
                    ReadPrediction(ref bits, ref backwardPrediction, motion, picture.BackwardHorizontal, picture.BackwardVertical);
                }
                bool inferredVector = picture.Kind == Mpeg2PictureKind.Predictive && (flags & Mpeg2MacroblockFlags.Forward) == 0;
                if (inferredVector)
                {
                    forwardPrediction = default;
                    flags |= Mpeg2MacroblockFlags.Forward;
                }
                Predict(address, flags, motion, inferredVector);
                ResetDc();
            }
            previousFlags = flags;
            int extraBlocks = sequence.ChromaVerticalShift == 0 ? 2 : 0;
            int pattern = ReadPattern(ref bits, flags, intra, extraBlocks);
            int x = address % sequence.Columns;
            int y = address / sequence.Columns;
            for (int block = 0, mask = 32 << extraBlocks; mask != 0; block++, mask >>= 1)
            {
                if ((pattern & mask) == 0) { continue; }
                bool chroma = block >= 4;
                ref int dc = ref stateY;
                int stride = sequence.LumaStride;
                int offset;
                switch (block)
                {
                    case < 4:
                        int lumaRow = y * 16 + (block >> 1) * (fieldDct ? 1 : 8);
                        if (fieldPicture) { lumaRow = lumaRow * 2 + parity; }
                        offset = lumaRow * stride + x * 16 + (block & 1) * 8;
                        if (fieldDct || fieldPicture) { stride *= 2; }
                        break;
                    default:
                        stride = sequence.ChromaStride;
                        bool fieldChroma = fieldDct && sequence.ChromaVerticalShift == 0;
                        int chromaRow = y * sequence.ChromaBlockHeight + ((block - 4) >> 1) * (fieldChroma ? 1 : 8);
                        if (fieldPicture) { chromaRow = chromaRow * 2 + parity; }
                        int chromaStart = sequence.LumaBytes;
                        if ((block & 1) == 0)
                        {
                            dc = ref stateCb;
                        }
                        else
                        {
                            dc = ref stateCr;
                            chromaStart += sequence.ChromaBytes;
                        }
                        offset = chromaStart + chromaRow * stride + x * 8;
                        if (fieldChroma || fieldPicture) { stride *= 2; }
                        break;
                }
                ulong nonzero = Mpeg2Coefficients.Read(ref bits, coefficients, ref dc, picture,
                    sequence.Quantization.GetMatrix(intra, chroma), chroma, intra, scale, !sequence.Extended);
                BlockInverseDct8x8.Write(coefficients, pixels[offset..], stride, intra, nonzero);
            }
        }

        private Mpeg2MotionMode DefaultMotion => fieldPicture ? Mpeg2MotionMode.Field : Mpeg2MotionMode.Frame;

        private Mpeg2MotionMode ReadMotion(scoped ref Mpeg2BitReader bits, Mpeg2MacroblockFlags flags)
        {
            if (picture.FramePrediction || (flags & (Mpeg2MacroblockFlags.Forward | Mpeg2MacroblockFlags.Backward)) == 0)
            {
                return DefaultMotion;
            }
            return bits.Read(2) switch
            {
                1 => Mpeg2MotionMode.Field,
                2 when fieldPicture => Mpeg2MotionMode.SplitField,
                2 => Mpeg2MotionMode.Frame,
                3 when picture.Kind == Mpeg2PictureKind.Predictive => Mpeg2MotionMode.DualPrime,
                _ => throw new InvalidDataException("The MPEG-2 motion mode is reserved for this picture.")
            };
        }

        private void ReadPrediction(scoped ref Mpeg2BitReader bits, scoped ref Mpeg2MotionPredictor predictor,
            Mpeg2MotionMode mode, int horizontal, int vertical)
        {
            if (fieldPicture) { predictor.ReadField(ref bits, mode, horizontal, vertical, parity); }
            else { predictor.ReadFrame(ref bits, mode, horizontal, vertical, picture.TopFieldFirst); }
        }

        private static int ReadPattern(scoped ref Mpeg2BitReader bits, Mpeg2MacroblockFlags flags, bool intra, int extraBlocks)
        {
            if (intra) { return (1 << (6 + extraBlocks)) - 1; }
            if ((flags & Mpeg2MacroblockFlags.Pattern) == 0) { return 0; }
            int pattern = Mpeg2Tables.CodedPattern.Read(ref bits) << extraBlocks | bits.Read(extraBlocks);
            if (pattern == 0)
            {
                throw new InvalidDataException("The MPEG-2 coded block pattern must include at least one block.");
            }
            return pattern;
        }

        private void PredictSkipped(int address)
        {
            ResetDc();
            switch (picture.Kind)
            {
                case Mpeg2PictureKind.Predictive:
                    forwardPrediction = default;
                    Predict(address, Mpeg2MacroblockFlags.Forward, DefaultMotion, inferredVector: true);
                    break;
                case Mpeg2PictureKind.Bidirectional when (previousFlags & Mpeg2MacroblockFlags.Intra) == 0:
                    Predict(address, previousFlags, DefaultMotion, inferredVector: true);
                    break;
                default:
                    throw new InvalidDataException("The MPEG-2 macroblock cannot be skipped in this prediction mode.");
            }
        }

        private void Predict(int address, Mpeg2MacroblockFlags flags, Mpeg2MotionMode motion, bool inferredVector)
        {
            bool usingForward = (flags & Mpeg2MacroblockFlags.Forward) != 0;
            bool usingBackward = (flags & Mpeg2MacroblockFlags.Backward) != 0;
            if (fieldPicture)
            {
                if (usingForward)
                {
                    bool useCurrentOpposite = secondField && picture.Kind == Mpeg2PictureKind.Predictive;
                    forwardPrediction.PredictField(pixels, forward, sequence, address, motion, parity, useCurrentOpposite,
                        average: false, inferredVector);
                }
                if (usingBackward)
                {
                    backwardPrediction.PredictField(pixels, backward, sequence, address, motion, parity, useCurrentOpposite: false,
                        average: usingForward, inferredVector);
                }
                return;
            }
            if (usingForward)
            {
                forwardPrediction.PredictFrame(pixels, forward, sequence, address, motion, average: false, picture.FullPelForward);
            }
            if (usingBackward)
            {
                backwardPrediction.PredictFrame(pixels, backward, sequence, address, motion, usingForward, picture.FullPelBackward);
            }
        }

        private void ResetDc() => stateY = stateCb = stateCr = 1 << (7 + picture.DcPrecision);

        private int ReadIncrement(scoped ref Mpeg2BitReader bits, int maximum)
        {
            int result = 0;
            int symbol;
            do
            {
                while (!sequence.Extended && bits.Remaining >= 11 && bits.Peek(11) == 0b00000001111)
                {
                    bits.Skip(11);
                }
                symbol = Mpeg2Tables.AddressIncrement.Read(ref bits);
                result += symbol < 0 ? 33 : symbol;
                if (result > maximum)
                {
                    throw new InvalidDataException("The MPEG-2 macroblock address exceeds its picture.");
                }
            }
            while (symbol < 0);
            return result;
        }
    }
}
