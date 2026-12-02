// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal partial class H264CabacSyntax<TWriter> : IH264EncodingSyntax
        where TWriter : struct, IH264CabacBinWriter
    {
        protected TWriter writer;
        protected readonly H264CabacMacroblockState state;
        protected readonly H264Picture target;
        protected readonly H264CabacContext[] contexts;
        private readonly H264SliceKind kind;
        private readonly int residualContextOffset;
        public int PreviousDelta { get; set; }
        public int ContextCount => contexts.Length;

        protected H264CabacSyntax(TWriter writer, H264CabacMacroblockState state,
            H264Picture target, H264SliceKind kind, int quantizer, bool transform8x8 = false)
        {
            this.writer = writer;
            this.state = state;
            this.target = target;
            this.kind = kind;
            contexts = kind switch
            {
                H264SliceKind.I => H264CabacIntraContexts.Create(quantizer),
                H264SliceKind.P => H264CabacPredictiveContexts.Create(quantizer, 0),
                H264SliceKind.B when transform8x8 => [.. H264CabacPredictiveContexts.Create(quantizer, 0),
                    .. H264CabacBidirectionalContexts.Create(quantizer, 0),
                    .. H264CabacTransformContexts.Create(quantizer, kind, 0)],
                H264SliceKind.B => [.. H264CabacPredictiveContexts.Create(quantizer, 0), .. H264CabacBidirectionalContexts.Create(quantizer, 0)],
                _ => throw new NotSupportedException("CABAC encoding supports I, P and B slices.")
            };
            residualContextOffset = GetContextIndex(85) - 85;
        }

        public void CopyContexts(Span<H264CabacContext> destination) => contexts.CopyTo(destination);
        public void RestoreContexts(ReadOnlySpan<H264CabacContext> source) => source.CopyTo(contexts);

        public void WriteBin(bool value, int context) => writer.WriteBin(value, ref contexts[GetContextIndex(context)]);

        private int GetContextIndex(int context) => kind switch
        {
            H264SliceKind.I => H264CabacIntraContexts.GetIndex(context),
            H264SliceKind.B when context is >= 24 and < 40 => H264CabacPredictiveContexts.ContextCount + context - 24,
            H264SliceKind.P or H264SliceKind.B => H264CabacPredictiveContexts.GetIndex(context),
            _ => throw new NotSupportedException("CABAC encoding supports I, P and B slices.")
        };

        public void WriteIntraType(int address)
        {
            state.Types[address] = 0;
            WriteBin(false, BeginIntraType(address));
        }

        public void WriteIntra16Type(int address, int mode, int pattern)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(mode);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mode, 3);
            if ((pattern & 15) is not (0 or 15) || pattern is < 0 or > 47)
            {
                throw new ArgumentOutOfRangeException(nameof(pattern));
            }
            bool predictive = kind == H264SliceKind.P;
            WriteBin(true, BeginIntraType(address));
            writer.WriteTermination(false);
            int suffix = predictive ? 18 : 6;
            bool ac = (pattern & 15) != 0;
            int chroma = pattern >> 4;
            WriteBin(ac, suffix);
            WriteBin(chroma != 0, suffix + 1);
            if (chroma != 0) { WriteBin(chroma == 2, suffix + (predictive ? 1 : 2)); }
            WriteBin((mode & 2) != 0, suffix + (predictive ? 2 : 3));
            WriteBin((mode & 1) != 0, suffix + (predictive ? 2 : 4));
            state.Types[address] = (byte)(1 + mode + 4 * chroma + (ac ? 12 : 0));
            state.Patterns[address] = (byte)pattern;
        }

        private int BeginIntraType(int address)
        {
            switch (kind)
            {
                case H264SliceKind.I:
                    return 3 + state.TypeCondition(state.Left(address)) + state.TypeCondition(state.Top(address));
                case H264SliceKind.P:
                    WriteBin(true, 14);
                    return 17;
                default:
                    throw new NotSupportedException("CABAC intra encoding requires an I or P slice.");
            }
        }

        public void WriteIntraMode(int mode, int predicted)
        {
            WriteBin(mode == predicted, 68);
            if (mode == predicted) { return; }
            int remaining = mode < predicted ? mode : mode - 1;
            for (int bit = 0; bit < 3; bit++) { WriteBin((remaining & (1 << bit)) != 0, 69); }
        }

        public void WriteChromaMode(int address, int mode = 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(mode);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(mode, 3);
            WriteBin(mode != 0, 64 + state.ChromaModeCondition(state.Left(address)) + state.ChromaModeCondition(state.Top(address)));
            if (mode >= 1) { WriteBin(mode >= 2, 67); }
            if (mode >= 2) { WriteBin(mode == 3, 67); }
            state.ChromaModes[address] = (byte)mode;
        }

        public void WriteSkip(int address, bool skipped)
        {
            int context = state.SkipCondition(state.Left(address)) + state.SkipCondition(state.Top(address));
            WriteBin(skipped, (kind == H264SliceKind.B ? 24 : 11) + context);
            state.Types[address] = skipped ? H264CabacMacroblockState.Skipped : H264CabacMacroblockState.Inter;
            if (skipped) { PreviousDelta = 0; }
        }

        public void WritePredictiveType()
        {
            WriteBin(false, 14); WriteBin(false, 15); WriteBin(false, 16);
        }

        internal void WriteBidirectionalDirectType(int address)
        {
            WriteBin(false, BidirectionalTypeContext(address));
            state.Types[address] = H264CabacMacroblockState.Direct;
        }

        internal void WriteBidirectionalSingleListType(int address, H264ReferenceList reference)
        {
            WriteBin(true, BidirectionalTypeContext(address));
            WriteBin(false, 30);
            WriteBin(reference == H264ReferenceList.L1, 32);
        }

        private int BidirectionalTypeContext(int address) =>
            27 + state.BidirectionalTypeCondition(state.Left(address)) + state.BidirectionalTypeCondition(state.Top(address));

        public void WritePattern(int address, int pattern)
        {
            (int left, int top) = state.PatternNeighbours(address);
            WriteBin((pattern & 1) != 0, H264CabacPatternContexts.TopLeftLuma(left, top));
            WriteBin((pattern & 2) != 0, H264CabacPatternContexts.TopRightLuma(top, pattern));
            WriteBin((pattern & 4) != 0, H264CabacPatternContexts.BottomLeftLuma(left, pattern));
            WriteBin((pattern & 8) != 0, H264CabacPatternContexts.BottomRightLuma(pattern));
            int chroma = pattern >> 4;
            WriteBin(chroma != 0, H264CabacPatternContexts.ChromaPresent(left, top));
            if (chroma != 0)
            {
                WriteBin(chroma == 2, H264CabacPatternContexts.ChromaAc(left, top));
            }
            state.Patterns[address] = (byte)pattern;
            if (pattern == 0) { PreviousDelta = 0; }
        }

        public void WriteQuantizerDelta(int delta)
        {
            if (delta is < -26 or > 25) { throw new ArgumentOutOfRangeException(nameof(delta)); }
            int mapped = delta <= 0 ? -2 * delta : 2 * delta - 1;
            WriteBin(mapped != 0, PreviousDelta == 0 ? 60 : 61);
            for (int index = 1; index <= mapped; index++) { WriteBin(index < mapped, index == 1 ? 62 : 63); }
            PreviousDelta = delta;
        }

        public void WriteMotionDifference(int difference, bool vertical, int neighbourSum)
        {
            int offset = vertical ? 47 : 40;
            int neighbour = neighbourSum > 32 ? 2 : neighbourSum > 2 ? 1 : 0;
            int magnitude = Math.Abs(difference);
            WriteBin(magnitude != 0, offset + neighbour);
            if (magnitude == 0) { return; }
            for (int index = 1; index < 9; index++)
            {
                WriteBin(magnitude > index, offset + Math.Min(index + 2, 6));
                if (magnitude == index) { break; }
            }
            if (magnitude >= 9) { WriteExpGolomb(magnitude - 9, 3); }
            writer.WriteBypass(difference < 0);
        }

        private void WriteExpGolomb(int value, int order)
        {
            while (value >= 1 << order)
            {
                writer.WriteBypass(true); value -= 1 << order++;
            }
            writer.WriteBypass(false);
            writer.WriteBypassBits((uint)value, order);
        }
    }
}
