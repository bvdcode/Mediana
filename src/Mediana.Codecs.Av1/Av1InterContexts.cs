// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Av1
{
    internal static class Av1InterContexts
    {
        internal static int IsInter(bool above, bool left, bool aboveIntra, bool leftIntra)
        {
            if (above && left)
            {
                return aboveIntra && leftIntra ? 3 : aboveIntra || leftIntra ? 1 : 0;
            }
            if (above && aboveIntra || left && leftIntra)
            {
                return 2;
            }
            return 0;
        }
    }
}
