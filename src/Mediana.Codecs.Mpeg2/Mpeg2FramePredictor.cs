// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Mpeg2
{
    internal struct Mpeg2FramePredictor
    {
        private Mpeg2MotionVector first;
        private Mpeg2MotionVector second;
        private int topReference;
        private int bottomReference;
        private Mpeg2MotionVector topOpposite;
        private Mpeg2MotionVector bottomOpposite;

        public void Read(scoped ref Mpeg2BitReader bits, Mpeg2FrameMotion mode, int horizontal, int vertical, bool topFirst)
        {
            switch (mode)
            {
                case Mpeg2FrameMotion.Frame:
                    first = second = Mpeg2MotionVector.Read(ref bits, first, horizontal, vertical);
                    break;
                case Mpeg2FrameMotion.Field:
                    topReference = bits.Read(1);
                    first = ReadField(ref bits, first, horizontal, vertical);
                    bottomReference = bits.Read(1);
                    second = ReadField(ref bits, second, horizontal, vertical);
                    break;
                case Mpeg2FrameMotion.DualPrime:
                    int x = Mpeg2MotionVector.ReadComponent(ref bits, first.X, horizontal);
                    int deltaX = ReadDualPrimeDelta(ref bits);
                    int y = Mpeg2MotionVector.ReadComponent(ref bits, first.Y >> 1, vertical);
                    int deltaY = ReadDualPrimeDelta(ref bits);
                    first = second = new(x, y * 2);
                    topOpposite = ScaleOpposite(x, y, topFirst ? 1 : 3, deltaX, deltaY - 1);
                    bottomOpposite = ScaleOpposite(x, y, topFirst ? 3 : 1, deltaX, deltaY + 1);
                    break;
                default:
                    throw new InvalidOperationException("Unexpected MPEG-2 frame prediction mode.");
            }
        }

        public readonly void Predict(Span<byte> target, ReadOnlySpan<byte> reference, Mpeg2Sequence sequence,
            int address, Mpeg2FrameMotion mode, bool average)
        {
            switch (mode)
            {
                case Mpeg2FrameMotion.Frame:
                    Mpeg2MotionCompensation.Apply(target, reference, sequence, address, first, average);
                    break;
                case Mpeg2FrameMotion.Field:
                    Mpeg2MotionCompensation.ApplyField(target, reference, sequence, address,
                        new(first.X, first.Y >> 1), 0, topReference, average);
                    Mpeg2MotionCompensation.ApplyField(target, reference, sequence, address,
                        new(second.X, second.Y >> 1), 1, bottomReference, average);
                    break;
                case Mpeg2FrameMotion.DualPrime:
                    Mpeg2MotionVector same = new(first.X, first.Y >> 1);
                    Mpeg2MotionCompensation.ApplyField(target, reference, sequence, address, same, 0, 0, average: false);
                    Mpeg2MotionCompensation.ApplyField(target, reference, sequence, address, same, 1, 1, average: false);
                    Mpeg2MotionCompensation.ApplyField(target, reference, sequence, address, topOpposite, 0, 1, average: true);
                    Mpeg2MotionCompensation.ApplyField(target, reference, sequence, address, bottomOpposite, 1, 0, average: true);
                    break;
                default:
                    throw new InvalidOperationException("Unexpected MPEG-2 frame prediction mode.");
            }
        }

        private static Mpeg2MotionVector ReadField(scoped ref Mpeg2BitReader bits, Mpeg2MotionVector prior,
            int horizontal, int vertical)
        {
            Mpeg2MotionVector vector = Mpeg2MotionVector.Read(ref bits, new(prior.X, prior.Y >> 1), horizontal, vertical);
            return new(vector.X, vector.Y * 2);
        }

        private static int ReadDualPrimeDelta(scoped ref Mpeg2BitReader bits)
        {
            return bits.Flag() ? (bits.Flag() ? -1 : 1) : 0;
        }

        private static Mpeg2MotionVector ScaleOpposite(int x, int y, int distance, int dx, int dy) =>
            new((x * distance + Math.Sign(x)) / 2 + dx, (y * distance + Math.Sign(y)) / 2 + dy);
    }
}
