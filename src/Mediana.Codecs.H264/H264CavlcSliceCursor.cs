// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal struct H264CavlcSliceCursor
    {
        private readonly int firstMacroblock;
        private readonly bool hasSkipRuns;
        private readonly bool adaptiveFields;
        private readonly H264SliceMap? sliceMap;
        private readonly int sliceIndex;
        private int remainingMacroblocks;
        private int nextMacroblock;
        private int remainingSkip;
        private bool readSkipRun;

        public H264CavlcSliceCursor(H264PictureLayout layout, H264SliceKind kind, int firstMacroblock, int endMacroblock,
            H264SliceMap? sliceMap = null, int sliceIndex = 0)
        {
            if (sliceMap is not null)
            {
                endMacroblock = layout.MacroblockCount;
            }
            if (firstMacroblock < 0 || endMacroblock <= firstMacroblock || endMacroblock > layout.MacroblockCount)
            {
                throw new ArgumentOutOfRangeException(nameof(endMacroblock));
            }
            if (layout.MacroblockAdaptiveFrameField && ((firstMacroblock | endMacroblock) & 1) != 0)
            {
                throw new InvalidDataException("An MBAFF slice must contain complete macroblock pairs.");
            }
            hasSkipRuns = kind switch
            {
                H264SliceKind.I or H264SliceKind.Si => false,
                H264SliceKind.P or H264SliceKind.B or H264SliceKind.Sp => true,
                _ => throw new NotSupportedException("The H.264 slice kind has no supported CAVLC cursor.")
            };
            this.firstMacroblock = firstMacroblock;
            adaptiveFields = layout.MacroblockAdaptiveFrameField;
            this.sliceMap = sliceMap;
            this.sliceIndex = sliceIndex;
            remainingMacroblocks = sliceMap?.MacroblockCount(sliceIndex) ?? endMacroblock - firstMacroblock;
            nextMacroblock = firstMacroblock;
            remainingSkip = 0;
            readSkipRun = hasSkipRuns;
        }

        public int RemainingSkip => remainingSkip;

        public void AdvanceSkippedMacroblocks(int count)
        {
            if (adaptiveFields || sliceMap is not null || (uint)count > (uint)remainingSkip)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }
            remainingSkip -= count;
            remainingMacroblocks -= count;
            nextMacroblock += count;
        }

        public bool MoveNext(ref H264BitReader bits, H264MacroblockGrid grid, out int address, out bool skipped)
        {
            address = nextMacroblock;
            skipped = false;
            if (remainingMacroblocks == 0)
            {
                return false;
            }
            if (remainingSkip == 0)
            {
                if (!bits.MoreRbspData())
                {
                    throw new InvalidDataException("The H.264 slice does not cover its declared macroblock range.");
                }
                if (readSkipRun)
                {
                    remainingSkip = bits.ReadUe(remainingMacroblocks);
                    readSkipRun = false;
                }
            }
            skipped = remainingSkip > 0;
            if (adaptiveFields && (address & 1) == 0)
            {
                bool field;
                if (remainingSkip >= 2)
                {
                    field = grid.InferFieldPair(address, firstMacroblock, sliceMap is H264SliceMap map ? map.Owners : []);
                }
                else
                {
                    field = bits.ReadFlag();
                }
                grid.SetFieldPair(address, field);
            }
            if (skipped)
            {
                remainingSkip--;
            }
            else
            {
                readSkipRun = hasSkipRuns;
            }
            remainingMacroblocks--;
            nextMacroblock++;
            if (remainingMacroblocks != 0 && sliceMap is H264SliceMap mapped)
            {
                ReadOnlySpan<int> owners = mapped.Owners;
                while (owners[nextMacroblock] != sliceIndex)
                {
                    nextMacroblock++;
                }
            }
            return true;
        }
    }
}
