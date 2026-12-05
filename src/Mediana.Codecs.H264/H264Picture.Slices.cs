// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        private bool borrowedSlice;

        public int FirstMacroblock { get; set; }

        internal H264Picture BorrowSlice(int firstMacroblock)
        {
            ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
            ArgumentOutOfRangeException.ThrowIfNegative(firstMacroblock);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(firstMacroblock, macroblocks);
            if (borrowedSlice || writablePixels is null || referenceLists != 1)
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
