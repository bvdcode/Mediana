// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Vadim Belov <https://belov.us>

namespace Mediana.Codecs.Vc3
{
    internal static class Vc3DcCodewords
    {
        internal static ReadOnlySpan<ushort> Get(int family) => family switch
        {
            1 or 4 => Family1,
            2 or 3 or 5 or 6 => Family2,
            _ => throw new ArgumentOutOfRangeException(nameof(family)),
        };

        private static ReadOnlySpan<ushort> Family1 =>
        [
            1541, 1542, 1543, 1544, 1545, 2048, 2050, 2051, 2052, 2058, 2571, 3073, 3596, 3597,
        ];

        private static ReadOnlySpan<ushort> Family2 =>
        [
            1536, 1539, 1540, 1541, 1542, 1543, 2049, 2050, 2056, 2569, 3082, 3083,
        ];
    }
}
