// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

using Mediana.Formats.Video;

namespace Mediana.Codecs.H264
{
    internal readonly record struct H264PictureGeometry
    {
        public H264PictureGeometry(H264SequenceParameterSet sequence, H264PictureStructure structure)
        {
            Layout = new(sequence, structure);
            Width = sequence.CodedWidth;
            Height = sequence.CodedHeight / (Layout.IsField ? 2 : 1);
            LumaSamples = checked(Width * Height);
            SampleBytes = sequence.LumaBitDepth <= 8 ? 1 : 2;
            MaximumSample = (1 << sequence.LumaBitDepth) - 1;
            ChromaVerticalScale = sequence.ChromaFormat switch
            {
                1 => 2,
                0 or 2 or 3 => 1,
                _ => throw new NotSupportedException("The H.264 picture has an unsupported chroma layout.")
            };
            ChromaHorizontalScale = sequence.ChromaFormat is 1 or 2 ? 2 : 1;
            ChromaMacroblockHeight = sequence.ChromaArrayType != 0 ? 16 / ChromaVerticalScale : 0;
            ChromaMacroblockSamples = 16 / ChromaHorizontalScale * ChromaMacroblockHeight;
            MacroblockSamples = 256 + 2 * ChromaMacroblockSamples;
            LumaMacroblockBytes = 256 * SampleBytes;
            ChromaMacroblockBytes = ChromaMacroblockSamples * SampleBytes;
            MacroblockBytes = MacroblockSamples * SampleBytes;
            LumaBytes = checked(LumaSamples * SampleBytes);
            ChromaBytes = HasChroma ? LumaBytes / (ChromaHorizontalScale * ChromaVerticalScale) : 0;
            LumaBlocks = LumaSamples / 16;
            ChromaBlocks = ChromaBytes / (16 * SampleBytes);
            Macroblocks = LumaSamples / 256;
        }

        public H264PictureLayout Layout { get; }
        public int Width { get; }
        public int Height { get; }
        public int LumaSamples { get; }
        public int LumaBytes { get; }
        public int ChromaBytes { get; }
        public int LumaBlocks { get; }
        public int ChromaBlocks { get; }
        public int Macroblocks { get; }
        public int ChromaVerticalScale { get; }
        public int ChromaHorizontalScale { get; }
        public int ChromaMacroblockHeight { get; }
        public int ChromaMacroblockSamples { get; }
        public int MacroblockSamples { get; }
        public int LumaMacroblockBytes { get; }
        public int ChromaMacroblockBytes { get; }
        public int MacroblockBytes { get; }
        public int SampleBytes { get; }
        public int MaximumSample { get; }
        public bool HasChroma => ChromaMacroblockHeight != 0;
    }
}
