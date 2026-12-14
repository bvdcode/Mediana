// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using System.Numerics;
using System.Runtime.Intrinsics;

namespace Mediana.Codecs.H264
{
    internal ref partial struct H264DeblockingContext
    {
        public readonly void FillAdaptiveStrengths(int current, int left, int top, int x, int y,
            bool field, int edgeStep, scoped Span<byte> vertical, scoped Span<byte> horizontal)
        {
            if (!Vector128.IsHardwareAccelerated || !BitConverter.IsLittleEndian || picture.HasSwitchingSlices)
            {
                FillScalarDirection(current, left, field, true, edgeStep, vertical);
                FillScalarDirection(current, top, field, false, edgeStep, horizontal);
                return;
            }

            int first = y / 4 * stride + x / 4;
            if ((flags[current] & H264MacroblockFlags.StationarySkip) != 0)
            {
                FillStationaryBorder(current, left, first, first - 4, field, true, vertical);
                FillStationaryBorder(current, top, first, first - (field ? 8 : 4) * stride, field, false, horizontal);
                return;
            }
            uint inter = ReadInterMask(first);
            uint residual = inter == 0 ? 0 : ReadResidualMask(current, first);
            // The mode grid stores the two fields in consecutive logical macroblock rows.
            FillAdaptiveMasks(current, left, first, first - 4, field, true, edgeStep,
                H264DeblockingGrid.Transpose(inter), H264DeblockingGrid.Transpose(residual), vertical);
            FillAdaptiveMasks(current, top, first, first - (field ? 8 : 4) * stride, field, false,
                edgeStep, inter, residual, horizontal);
        }

        private readonly void FillStationaryBorder(int current, int previous, int first, int previousFirst,
            bool field, bool vertical, scoped Span<byte> strengths)
        {
            strengths.Clear();
            if (previous < 0)
            {
                return;
            }
            if ((flags[previous] & H264MacroblockFlags.StationarySkip) != 0)
            {
                // Even zero vectors can reference different pictures across a slice boundary.
                int p = previousFirst + 3 * (vertical ? 1 : stride);
                int strength = AdaptivePredictionStrength(p, first, previous, current, field,
                    CapturedReferences(previous), CapturedReferences(current));
                strengths[..4].Fill((byte)strength);
                return;
            }

            FillAdaptiveMasks(current, previous, first, previousFirst, field, vertical, 4, AllEdges, 0, strengths, stationary: true);
        }

        private readonly void FillScalarDirection(int current, int previous, bool field, bool vertical,
            int edgeStep, scoped Span<byte> strengths)
        {
            (int x, int y) = picture.Grid.Position(current);
            int firstEdge = previous < 0 ? edgeStep : 0;
            (int left, int top) = firstEdge == 0 ? picture.Grid.Position(previous) : (x, y);
            strengths.Clear();
            for (int edge = firstEdge; edge < 16; edge += edgeStep)
            {
                int qx = vertical ? x + edge : x;
                int qy = vertical ? y : y + edge;
                int px = edge == 0 ? left + (vertical ? 12 : 0) : qx - (vertical ? 4 : 0);
                int py = edge == 0 ? top + (vertical ? 0 : 12) : qy - (vertical ? 0 : 4);
                int prior = edge == 0 ? previous : current;
                for (int segment = 0; segment < 4; segment++)
                {
                    int dx = vertical ? 0 : segment * 4;
                    int dy = vertical ? segment * 4 : 0;
                    strengths[edge + segment] = (byte)AdaptiveStrength(prior, px + dx, py + dy, field,
                        current, qx + dx, qy + dy, field, vertical);
                }
            }
        }

        private readonly void FillAdaptiveMasks(int current, int previous, int first, int previousFirst, bool field,
            bool vertical, int edgeStep, uint inter, uint residual, scoped Span<byte> strengths, bool stationary = false)
        {
            int firstEdge = previous < 0 ? edgeStep : 0;
            uint motionEdges = FillBoundaryMasks(previous, previousFirst, inter, residual, vertical,
                firstEdge, edgeStep, field && !vertical, strengths);
            if (stationary)
            {
                motionEdges &= BorderEdge;
            }
            if (motionEdges == 0)
            {
                return;
            }
            H264PictureReferences? currentSlice = CapturedReferences(current);
            H264PictureReferences? previousSlice = (motionEdges & BorderEdge) != 0 ? CapturedReferences(previous) : null;
            int offset = vertical ? 1 : stride;
            uint interior = motionEdges & ~BorderEdge;
            if (interior != 0 && IsUniformPrediction(first))
            {
                int position = EdgePosition(first, BitOperations.TrailingZeroCount(interior), vertical);
                // Validate the shared references before skipping identical interior predictions.
                _ = AdaptivePredictionStrength(position - offset, position, current, current, field, currentSlice, currentSlice);
                motionEdges &= BorderEdge;
            }
            while (motionEdges != 0)
            {
                int segment = BitOperations.TrailingZeroCount(motionEdges);
                int q = EdgePosition(first, segment, vertical);
                int p = segment < 4 ? previousFirst + 3 * offset + segment * (vertical ? stride : 1) : q - offset;
                strengths[segment] = (byte)AdaptivePredictionStrength(p, q, segment < 4 ? previous : current,
                    current, field, segment < 4 ? previousSlice : currentSlice, currentSlice);
                motionEdges &= motionEdges - 1;
            }
        }

        public readonly int AdaptiveStrength(H264NeighbourLocation previous, H264NeighbourLocation current, bool vertical)
        {
            (int px, int py) = picture.Grid.Position(previous.Address);
            (int qx, int qy) = picture.Grid.Position(current.Address);
            px += previous.X;
            py += previous.Y;
            qx += current.X;
            qy += current.Y;
            return AdaptiveStrength(previous.Address, px, py, picture.Grid.IsField(previous.Address),
                current.Address, qx, qy, picture.Grid.IsField(current.Address), vertical);
        }

        private readonly int AdaptiveStrength(int previous, int px, int py, bool pField,
            int current, int qx, int qy, bool qField, bool vertical)
        {
            int p = picture.BlockIndex(0, px, py);
            int q = picture.BlockIndex(0, qx, qy);
            if (modes[p] != H264Picture.InterMode || modes[q] != H264Picture.InterMode ||
                ((flags[previous] | flags[current]) & H264MacroblockFlags.SwitchingSlice) != 0)
            {
                return previous != current && (vertical || !pField && !qField) ? 4 : 3;
            }
            if (HasResidual(px, py, p, previous) || HasResidual(qx, qy, q, current))
            {
                return 2;
            }
            if (pField != qField)
            {
                return 1;
            }
            return AdaptivePredictionStrength(p, q, previous, current, qField, CapturedReferences(previous), CapturedReferences(current));
        }

        private readonly H264PictureReferences? CapturedReferences(int macroblock) =>
            referencesL0 is null && referencesL1 is null ? picture.ReferenceLists(macroblock) : null;

        private readonly int AdaptivePredictionStrength(int p, int q, int previous, int current, bool qField,
            H264PictureReferences? previousSlice, H264PictureReferences? currentSlice)
        {
            H264PictureIdentity? p0 = AdaptiveReference(H264ReferenceList.L0, p, previous, qField, previousSlice);
            H264PictureIdentity? q0 = AdaptiveReference(H264ReferenceList.L0, q, current, qField, currentSlice);
            H264PictureIdentity? p1 = picture.HasBidirectionalMotion ? AdaptiveReference(H264ReferenceList.L1, p, previous, qField, previousSlice) : null;
            H264PictureIdentity? q1 = picture.HasBidirectionalMotion ? AdaptiveReference(H264ReferenceList.L1, q, current, qField, currentSlice) : null;
            return PredictionStrength(p, q, p0, q0, p1, q1, qField ? 2 : 4);
        }

        private readonly H264PictureIdentity? AdaptiveReference(H264ReferenceList list, int position, int macroblock,
            bool field, H264PictureReferences? slice)
        {
            int index = list switch
            {
                H264ReferenceList.L0 => indicesL0[position],
                H264ReferenceList.L1 => indicesL1[position],
                _ => throw new ArgumentOutOfRangeException(nameof(list))
            };
            if (index == byte.MaxValue)
            {
                return null;
            }
            if (slice is not null)
            {
                return slice.Resolve(list, index, macroblock, field);
            }
            return SuppliedReference(list, index, macroblock, field);
        }

        private readonly H264PictureIdentity SuppliedReference(H264ReferenceList list, int index, int macroblock, bool field)
        {
            IReadOnlyList<H264ReferencePicture?>? references = list switch
            {
                H264ReferenceList.L0 => referencesL0,
                H264ReferenceList.L1 => referencesL1,
                _ => throw new ArgumentOutOfRangeException(nameof(list))
            };
            if (references is null)
            {
                return picture.ReferenceLists(macroblock).Resolve(list, index, macroblock, field);
            }
            int frameIndex = field ? index / 2 : index;
            if ((uint)frameIndex >= (uint)references.Count || references[frameIndex] is not H264ReferencePicture reference)
            {
                throw new InvalidDataException("An adaptive deblocking edge refers to an unavailable picture.");
            }
            return field ? reference.Identity.ForAdaptiveField(macroblock, index) : reference.Identity;
        }
    }
}
