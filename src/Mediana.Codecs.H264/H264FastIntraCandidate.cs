// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal static class H264FastIntraCandidate
    {
        private const int IntraExtraSignalingBits = 6;
        private const int ZeroMotionDifferenceBits = 2;

        internal static bool TryWrite(H264CabacEncodingSyntax syntax, H264SourceMacroblock source, H264Picture target,
            int address, int x, int y, int qp, int temporalDifference, int estimatedVectorBits,
            Span<byte> intra, H264FastIntraScore? knownScore, H264FastIntraLumaScore? knownLuma, Span<int> coefficients, int delta = 0)
        {
            int intraBudget = temporalDifference - SignalingDifference(qp, estimatedVectorBits);
            if (intraBudget <= 0)
            {
                return false;
            }

            H264FastIntraScore? candidate = knownScore ?? Score(source, target, x, y, intraBudget, intra, knownLuma);
            if (candidate is not H264FastIntraScore score || score.Difference >= intraBudget)
            {
                return false;
            }
            Write(syntax, source, target, address, x, y, qp, score, intra, coefficients, delta);
            return true;
        }

        internal static H264FastIntraScore? Score(H264SourceMacroblock source, H264Picture target,
            int x, int y, int budget, Span<byte> intra, H264FastIntraLumaScore? knownLuma)
        {
            H264FastIntraLumaScore selected = knownLuma ?? ScoreLuma(source, target, x, y, intra);
            if (selected.Difference >= budget)
            {
                return null;
            }
            int chromaMode = H264ChromaModeSearch.Select(target, x, y, source.Chroma, intra[256..], out int chroma);
            return new(selected.Mode, chromaMode, selected.Difference, chroma);
        }

        internal static H264FastIntraLumaScore ScoreLuma(H264SourceMacroblock source, H264Picture target,
            int x, int y, Span<byte> intra)
        {
            int mode = H264Intra16ModeSearch.Select(source, target, x, y, intra[..256], out int luma);
            return new(mode, luma);
        }

        internal static void Write(H264CabacEncodingSyntax syntax, H264SourceMacroblock source, H264Picture target,
            int address, int x, int y, int qp, H264FastIntraScore score, Span<byte> intra, Span<int> coefficients, int delta = 0)
        {
            bool lumaMatchesPrediction = score.Luma == 0;
            if (!lumaMatchesPrediction)
            {
                target.PredictMacroblock(0, x, y, score.Mode, intra[..256]);
            }
            syntax.WriteSkip(address, false);
            H264Intra16Encoder.WriteCabac(syntax, source, target, address, x, y, qp, score.Mode, score.ChromaMode, intra,
                coefficients, lumaMatchesPrediction, delta);
        }

        internal static int SignalingDifference(int qp, int estimatedVectorBits)
        {
            int vectorOverhead = estimatedVectorBits - ZeroMotionDifferenceBits;
            int sadPerBit = 1 << Math.Max((qp - 12) / 6, 0);
            return sadPerBit * (IntraExtraSignalingBits - vectorOverhead);
        }
    }
}
