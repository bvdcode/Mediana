// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal class H264CabacReader
    {
        private readonly H264CabacContext[] contexts;
        private H264CabacDecoder decoder;

        public H264CabacReader(ref H264BitReader bits, H264SliceHeader header)
        {
            if (!header.Picture.Cabac)
            {
                throw new NotSupportedException("The CABAC reader requires arithmetic entropy coding.");
            }
            contexts = H264CabacDecodingContexts.Create(header);
            bits.AlignOne();
            decoder = new H264CabacDecoder(ref bits);
        }

        public bool Read(ref H264BitReader bits, int contextIndex) =>
            decoder.ReadBin(ref bits, ref contexts[contextIndex]);

        internal void ReadIntraModes(ref H264BitReader bits, scoped Span<H264IntraModeCode> modes) =>
            decoder.ReadIntraModes(ref bits, ref contexts[68], ref contexts[69], modes);

        internal void ReadPreparedBlock(ref H264BitReader bits, int qp, scoped Span<int> coefficients,
            out H264ResidualSymmetry symmetry, out int dcLevel, bool field, int bitDepth)
        {
            int start = H264CabacResidual.Frame8x8SignificantBase + (field ? H264CabacResidual.Field8x8ContextOffset : 0);
            decoder.ReadPreparedBlock(ref bits, contexts.AsSpan(start, 24), contexts.AsSpan(H264CabacResidual.Luma8x8LevelBase, 10),
                qp, coefficients, out symmetry, out dcLevel, field, bitDepth);
        }

        internal int ReadLinearBlock(ref H264BitReader bits, int coded, int significant, int last, int level,
            int continuation, scoped Span<int> coefficients, int bitDepth) =>
            decoder.ReadLinearBlock(ref bits, contexts, coded, significant, last, level, continuation, coefficients, bitDepth + 7);

        internal int ReadMappedBlock(ref H264BitReader bits, int significant, int last, int level, int continuation,
            ReadOnlySpan<byte> significance, ReadOnlySpan<byte> final, scoped Span<int> coefficients, int bitDepth) =>
            decoder.ReadMappedBlock(ref bits, contexts.AsSpan(significant), contexts.AsSpan(last),
                contexts.AsSpan(level, continuation + 6), significance, final, coefficients, bitDepth + 7);

        public bool Bypass(ref H264BitReader bits) => decoder.ReadBypass(ref bits);
        public uint Bits(ref H264BitReader bits, int count) => decoder.ReadBypassBits(ref bits, count);
        public bool Termination(ref H264BitReader bits) => decoder.ReadTermination(ref bits);
        public void Restart(ref H264BitReader bits) => decoder = new H264CabacDecoder(ref bits);

        public void ReadSliceBoundary(ref H264BitReader bits, bool expectedEnd)
        {
            if (Termination(ref bits) != expectedEnd)
            {
                throw new InvalidDataException("The H.264 CABAC slice does not end at its declared macroblock boundary.");
            }
        }
    }
}
