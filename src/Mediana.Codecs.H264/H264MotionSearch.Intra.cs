// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.H264
{
    internal ref partial struct H264MotionSearch
    {
        private void ProbeSpatial(H264Picture target, int quantizer, int limit, scoped ref H264FastIntraProbe probe)
        {
            const int minimumLead = 192;
            int signaling = H264FastIntraCandidate.SignalingDifference(quantizer, estimatedVectorBits: 2);
            int budget = best - signaling - minimumLead;
            if (budget <= 0)
            {
                return;
            }

            H264SourceMacroblock input = new(source);
            probe.LumaScore ??= H264FastIntraCandidate.ScoreLuma(input, target, position.X, position.Y, probe.Prediction);
            probe.Score ??= H264FastIntraCandidate.Score(input, target,
                position.X, position.Y, budget, probe.Prediction, probe.LumaScore);
            if (probe.Score is not H264FastIntraScore candidate)
            {
                return;
            }

            int required = candidate.Difference + signaling + Math.Max(minimumLead, candidate.Difference / 4);
            if (best <= required)
            {
                return;
            }

            int x = Math.Clamp(predicted.X, -limit, limit);
            int y = Math.Clamp(predicted.Y, -limit, limit);
            if (((x | y) & 3) != 0 && interpolation?.IntegerMotionSearch != true)
            {
                H264MotionSearch fractional = this;
                fractional.IncludeChroma();
                fractional.Evaluate(x, y);
                if (fractional.best <= required)
                {
                    return;
                }
            }

            probe.Selected = true;
        }
    }
}
