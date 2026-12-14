// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal struct H264PlaneSliceBuilder
    {
        private List<H264SliceRegion>? slices;
        private H264SliceHeader? previous;
        private ReadOnlyMemory<byte> payload;
        private H264BitReaderCheckpoint checkpoint;

        public void Append(H264SliceHeader header, ReadOnlyMemory<byte> data, H264BitReaderCheckpoint start)
        {
            if (previous?.FirstMacroblock == header.FirstMacroblock)
            {
                throw new InvalidDataException("Two H.264 slices start at the same macroblock in one plane.");
            }
            if ((!header.Sequence.AllowsArbitrarySliceOrder || header.Picture.Cabac) &&
                (previous is null ? header.FirstMacroblock != 0 : header.FirstMacroblock <= previous.FirstMacroblock))
            {
                throw new InvalidDataException("The H.264 profile requires slices in increasing macroblock order.");
            }
            if (previous is not null)
            {
                (slices ??= []).Add(new H264SliceRegion(previous, header.FirstMacroblock, payload, checkpoint));
            }
            previous = header;
            payload = data;
            checkpoint = start;
        }

        public readonly IReadOnlyList<H264SliceRegion> Complete()
        {
            if (previous is null)
            {
                throw new InvalidDataException("The H.264 picture is missing a coded plane.");
            }
            H264SliceRegion last = new(previous, previous.Layout.MacroblockCount, payload, checkpoint);
            if (slices is null)
            {
                return [last];
            }
            slices.Add(last);
            return slices;
        }
    }
}
