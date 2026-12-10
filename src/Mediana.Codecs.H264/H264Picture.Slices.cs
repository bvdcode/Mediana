// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        private bool borrowedSlice;
        private int mappedMacroblock = -1;

        public int FirstMacroblock { get; set; }
        internal H264SliceMap? SliceMap { get; set; }
        internal ReadOnlySpan<int> SliceOwners => SliceMap is H264SliceMap map ? map.Owners : [];

        internal void BeginMappedMacroblock(int address) => mappedMacroblock = address;

        internal void EndSliceReconstruction()
        {
            FirstMacroblock = 0;
            mappedMacroblock = -1;
        }

        internal bool SharesSlice(int address, int previous, int firstMacroblock) => SliceMap is H264SliceMap map
            ? map.Owners[address] == map.Owners[previous] : previous >= firstMacroblock;

        internal H264Picture BorrowSlice(int firstMacroblock)
        {
            ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
            ArgumentOutOfRangeException.ThrowIfNegative(firstMacroblock);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(firstMacroblock, macroblocks);
            if (borrowedSlice || publishedPixels is not null || lumaPixels.IsEmpty || referenceLists != 1)
            {
                throw new InvalidOperationException("Only an owned unpublished I/P picture can supply slice views.");
            }

            H264Picture slice = (H264Picture)MemberwiseClone();
            slice.FirstMacroblock = firstMacroblock;
            slice.borrowedSlice = true;
            return slice;
        }
    }
}
