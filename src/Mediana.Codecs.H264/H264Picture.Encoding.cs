// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        private bool borrowedEncodingSlice;

        internal H264Picture BorrowEncodingSlice(int firstMacroblock)
        {
            ObjectDisposedException.ThrowIf(lumaPixels.IsEmpty, this);
            ArgumentOutOfRangeException.ThrowIfNegative(firstMacroblock);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(firstMacroblock, macroblocks);
            if (borrowedEncodingSlice || writablePixels is null || referenceLists != 1)
            {
                throw new InvalidOperationException("Only an owned unpublished I/P picture can supply encoding slices.");
            }

            H264Picture slice = (H264Picture)MemberwiseClone();
            slice.FirstMacroblock = firstMacroblock;
            slice.borrowedEncodingSlice = true;
            return slice;
        }

        public void ResetForEncoding() => ResetEncodingWorkspace(1);

        internal void ResetForBidirectionalEncoding() => ResetEncodingWorkspace(2);

        private void ResetEncodingWorkspace(int lists)
        {
            ObjectDisposedException.ThrowIf(lumaPixels.IsEmpty, this);
            if (borrowedEncodingSlice || writablePixels is null || referenceLists != lists)
            {
                throw new InvalidOperationException("Encoding requires owned, unpublished reconstruction storage with the matching reference lists.");
            }
            Metadata.Clear();
            Modes.Fill(byte.MaxValue);
            ReferenceIndices(H264ReferenceList.L0).Fill(byte.MaxValue);
            if (referenceLists == 2)
            {
                ReferenceIndices(H264ReferenceList.L1).Fill(byte.MaxValue);
            }
            FirstMacroblock = 0;
        }
    }
}
