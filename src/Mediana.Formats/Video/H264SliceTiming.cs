// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Formats.Video
{
    internal readonly record struct H264SliceTiming(H264SequenceParameterSet Sequence, H264PictureParameterSet Picture,
        H264PictureStructure Structure, bool IsIdr, int ReferenceIndicator, int FirstMacroblock, int FrameNumber,
        int PictureOrderLsb, int DeltaPictureOrderBottom, int DeltaPictureOrder0, int DeltaPictureOrder1,
        bool NoOutputOfPriorPictures, bool ResetsReferences)
    {
        public H264SliceTiming(H264SliceHeader header)
            : this(header.Sequence, header.Picture, header.Structure, header.IsIdr, header.ReferenceIndicator,
                header.FirstMacroblock, header.FrameNumber, header.PictureOrderLsb, header.DeltaPictureOrderBottom,
                header.DeltaPictureOrder0, header.DeltaPictureOrder1, header.NoOutputOfPriorPictures,
                H264FieldPairing.ResetsReferences(header))
        {
        }

        public bool IsField => H264PictureLayout.IsFieldPicture(Sequence, Structure);
    }
}
