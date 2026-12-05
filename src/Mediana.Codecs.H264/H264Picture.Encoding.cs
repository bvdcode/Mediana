// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264Picture
    {
        public void ResetForEncoding() => ResetEncodingWorkspace(1);

        internal void ResetForBidirectionalEncoding() => ResetEncodingWorkspace(2);

        private void ResetEncodingWorkspace(int lists)
        {
            ObjectDisposedException.ThrowIf(metadata.IsEmpty, this);
            if (borrowedSlice || publishedPixels is not null || referenceLists != lists)
            {
                throw new InvalidOperationException("Encoding requires owned, unpublished storage with the matching reference lists.");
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
