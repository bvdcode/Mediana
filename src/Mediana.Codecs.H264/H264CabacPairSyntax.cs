// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal struct H264CabacPairSyntax(H264Picture picture, H264SliceHeader header,
        H264CabacReader reader, H264CabacMacroblockState state)
    {
        private bool bottomSkipped;
        private bool bottomPrefetched;

        public bool ReadSkip(ref H264BitReader bits, int address)
        {
            if (!picture.Layout.MacroblockAdaptiveFrameField)
            {
                return ReadFlag(ref bits, state.SkipContext(address));
            }
            if ((address & 1) != 0)
            {
                if (bottomPrefetched)
                {
                    bottomPrefetched = false;
                    return bottomSkipped;
                }
                return ReadFlag(ref bits, state.SkipContext(address));
            }
            H264CabacPairContext pair = state.PairContext(address);
            if (header.Kind == H264SliceKind.I)
            {
                picture.Grid.SetFieldPair(address, reader.Read(ref bits, pair.FieldContext));
                return false;
            }
            bool skipped = ReadFlag(ref bits, pair.UpperSkip(state));
            if (skipped)
            {
                state.Types[address] = H264CabacMacroblockState.Skipped;
                bottomSkipped = ReadFlag(ref bits, pair.LowerSkip(state));
                bottomPrefetched = true;
            }
            bool field = skipped && bottomSkipped ? pair.InferredField : reader.Read(ref bits, pair.FieldContext);
            picture.Grid.SetFieldPair(address, field);
            return skipped;
        }

        private bool ReadFlag(ref H264BitReader bits, int context) => header.Kind switch
        {
            H264SliceKind.I => false,
            H264SliceKind.P => H264CabacMacroblockSyntax.ReadSkip(ref bits, reader, context),
            H264SliceKind.B => H264CabacMacroblockSyntax.ReadBidirectionalSkip(ref bits, reader, context),
            _ => throw new NotSupportedException("CABAC reconstruction supports I, P and B slices.")
        };
    }
}
