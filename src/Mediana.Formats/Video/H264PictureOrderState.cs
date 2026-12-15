// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal readonly record struct H264PictureOrderState
    {
        private H264SequenceParameterSet? Sequence { get; init; }
        private int PreviousFrameNumber { get; init; }
        private int PreviousReferenceFrameNumber { get; init; }
        private H264PictureStructure PreviousStructure { get; init; }
        private bool PreviousWasReference { get; init; }
        private bool PreviousFieldPaired { get; init; }
        private int FrameNumberOffset { get; init; }
        private int ReferenceOrderMsb { get; init; }
        private int ReferenceOrderLsb { get; init; }
        public H264PictureOrder Current { get; private init; }

        public H264PictureOrderState Advance(H264SliceHeader header) => Advance(header, out _);

        public H264PictureOrderState Advance(H264SliceHeader header, out H264FrameNumberGap gap) =>
            Advance(new H264SliceTiming(header), out gap);

        public H264PictureOrderState Advance(in H264SliceTiming header, out H264FrameNumberGap gap)
        {
            H264SequenceParameterSet sequence = header.Sequence;
            if (!header.IsIdr && Sequence != sequence)
            {
                throw new NotSupportedException("H.264 picture ordering must begin with an IDR picture.");
            }
            int maximumNumber = 1 << sequence.FrameNumberBits;
            bool fieldPicture = header.Layout.IsField;
            bool reference = header.ReferenceIndicator != 0;
            bool reset = header.ResetsReferences;
            bool pairCandidate = !PreviousFieldPaired && H264FieldPairing.IsCandidate(PreviousStructure,
                PreviousFrameNumber, PreviousWasReference, header);
            bool complementaryField = pairCandidate && !reset;
            gap = FindGap(header, maximumNumber, pairCandidate && reference);
            long frameOffset = ReadFrameOffset(header, maximumNumber, gap);
            long msb = 0;
            long top;
            long bottom;
            switch (sequence.PictureOrderType)
            {
                case 0:
                    int previousMsb = header.IsIdr ? 0 : ReferenceOrderMsb;
                    int previousLsb = header.IsIdr ? 0 : ReferenceOrderLsb;
                    int maximumLsb = 1 << sequence.PictureOrderBits;
                    msb = previousMsb;
                    if (header.PictureOrderLsb < previousLsb && previousLsb - header.PictureOrderLsb >= maximumLsb / 2)
                    {
                        msb += maximumLsb;
                    }
                    else if (header.PictureOrderLsb > previousLsb && header.PictureOrderLsb - previousLsb > maximumLsb / 2)
                    {
                        msb -= maximumLsb;
                    }
                    top = msb + header.PictureOrderLsb;
                    bottom = fieldPicture ? top : top + header.DeltaPictureOrderBottom;
                    break;
                case 1:
                    long expected = ExpectedTypeOneOrder(sequence, frameOffset + header.FrameNumber, reference);
                    top = expected + header.DeltaPictureOrder0;
                    bottom = top + sequence.TopToBottomPictureOrderOffset + (fieldPicture ? 0 : header.DeltaPictureOrder1);
                    break;
                case 2:
                    top = header.IsIdr ? 0 : 2 * (frameOffset + header.FrameNumber) - (header.ReferenceIndicator == 0 ? 1 : 0);
                    bottom = top;
                    if (!header.IsIdr && (top < Current.Value || (top == Current.Value && !complementaryField)))
                    {
                        throw new InvalidDataException("H.264 type-two picture order must increase between resets.");
                    }
                    break;
                default:
                    throw new InvalidDataException("Invalid H.264 picture order type.");
            }
            H264PictureOrder order = CreateOrder(top, bottom, header.Structure);
            if (header.IsIdr && order.Value != 0)
            {
                throw new InvalidDataException("An H.264 IDR picture must start at picture order zero.");
            }
            if (reset)
            {
                order = CreateOrder(top - order.Value, bottom - order.Value, header.Structure);
            }
            return new H264PictureOrderState
            {
                Sequence = sequence,
                PreviousFrameNumber = reset ? 0 : header.FrameNumber,
                PreviousReferenceFrameNumber = reference ? (reset ? 0 : header.FrameNumber)
                    : gap.Count == 0 ? PreviousReferenceFrameNumber : (header.FrameNumber + maximumNumber - 1) % maximumNumber,
                PreviousStructure = header.Structure,
                PreviousWasReference = reference,
                PreviousFieldPaired = complementaryField,
                FrameNumberOffset = reset ? 0 : Bounded(frameOffset),
                ReferenceOrderMsb = header.ReferenceIndicator == 0 ? ReferenceOrderMsb : reset ? 0 : Bounded(msb),
                ReferenceOrderLsb = header.ReferenceIndicator == 0 ? ReferenceOrderLsb : reset ? order.Top : header.PictureOrderLsb,
                Current = order
            };
        }

        private H264FrameNumberGap FindGap(in H264SliceTiming header, int maximum, bool complementaryReference)
        {
            int expected = (PreviousReferenceFrameNumber + 1) % maximum;
            if (header.IsIdr || header.FrameNumber == expected || complementaryReference)
            {
                return default;
            }
            if (header.FrameNumber == PreviousReferenceFrameNumber || !header.Sequence.FrameNumberGapsAllowed)
            {
                throw new InvalidDataException("The H.264 frame number repeats a reference frame or indicates missing pictures.");
            }
            int count = (header.FrameNumber - expected + maximum) % maximum;
            return new(expected, count, OffsetAfterPrevious(expected, maximum));
        }

        private long ReadFrameOffset(in H264SliceTiming header, int maximum, H264FrameNumberGap gap)
        {
            if (header.IsIdr || header.Sequence.PictureOrderType == 0)
            {
                return 0;
            }
            return gap.Count == 0 ? OffsetAfterPrevious(header.FrameNumber, maximum) : gap.FrameOffset(header.FrameNumber, maximum);
        }

        private long OffsetAfterPrevious(int frameNumber, int maximum) =>
            (long)FrameNumberOffset + (PreviousFrameNumber > frameNumber ? maximum : 0);

        internal static H264PictureOrder InferNonExistingOrder(H264SequenceParameterSet sequence, long absoluteFrame)
        {
            (long top, long bottom) = sequence.PictureOrderType switch
            {
                0 => (0, 0),
                1 => InferTypeOneOrder(sequence, absoluteFrame),
                2 => (2 * absoluteFrame, 2 * absoluteFrame),
                _ => throw new InvalidDataException("Invalid H.264 picture order type.")
            };
            return CreateOrder(top, bottom, H264PictureStructure.Frame);
        }

        private static (long Top, long Bottom) InferTypeOneOrder(H264SequenceParameterSet sequence, long absoluteFrame)
        {
            long top = ExpectedTypeOneOrder(sequence, absoluteFrame, reference: true);
            return (top, top + sequence.TopToBottomPictureOrderOffset);
        }

        private static long ExpectedTypeOneOrder(H264SequenceParameterSet sequence, long frameNumber, bool reference)
        {
            H264PictureOrderCycle cycle = sequence.PictureOrderCycle;
            long absoluteFrame = cycle.Count == 0 ? 0 : frameNumber;
            if (!reference && absoluteFrame > 0)
            {
                absoluteFrame--;
            }
            long expected = 0;
            if (absoluteFrame > 0)
            {
                long delta = 0;
                for (int index = 0; index < cycle.Count; index++)
                {
                    delta += cycle[index];
                }
                expected = (absoluteFrame - 1) / cycle.Count * delta;
                for (int index = 0; index <= (absoluteFrame - 1) % cycle.Count; index++)
                {
                    expected += cycle[index];
                }
            }
            return reference ? expected : expected + sequence.NonReferencePictureOrderOffset;
        }

        private static H264PictureOrder CreateOrder(long top, long bottom, H264PictureStructure structure) => structure switch
        {
            H264PictureStructure.Frame => new(Bounded(top), Bounded(bottom), structure),
            H264PictureStructure.TopField => new(Bounded(top), 0, structure),
            H264PictureStructure.BottomField => new(0, Bounded(bottom), structure),
            _ => throw new ArgumentOutOfRangeException(nameof(structure))
        };

        private static int Bounded(long value) => value is >= int.MinValue and <= int.MaxValue ? (int)value
            : throw new InvalidDataException("An H.264 picture order value exceeds the signed 32-bit range.");
    }
}
